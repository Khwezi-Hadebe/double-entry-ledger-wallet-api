using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace WalletLedger.Core.Data.Migrations
{
    /// <summary>
    /// Rules the database enforces on its own, so a bug or a manual SQL session cannot quietly break the books:
    /// journal rows are append-only, and every entry must balance by the time its transaction commits.
    /// </summary>
    public partial class AddLedgerInvariants : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE FUNCTION reject_change() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    RAISE EXCEPTION '% is append-only: % is not allowed', TG_TABLE_NAME, TG_OP
                        USING ERRCODE = 'restrict_violation';
                END $$;

                CREATE TRIGGER journal_entries_append_only
                    BEFORE UPDATE OR DELETE OR TRUNCATE ON journal_entries
                    FOR EACH STATEMENT EXECUTE FUNCTION reject_change();

                CREATE TRIGGER postings_append_only
                    BEFORE UPDATE OR DELETE OR TRUNCATE ON postings
                    FOR EACH STATEMENT EXECUTE FUNCTION reject_change();

                CREATE FUNCTION assert_entry_balanced() RETURNS trigger LANGUAGE plpgsql AS $$
                DECLARE
                    checked_entry uuid;
                    line_count int;
                    difference numeric;
                BEGIN
                    IF TG_TABLE_NAME = 'journal_entries' THEN
                        checked_entry := NEW.id;
                    ELSE
                        checked_entry := NEW.entry_id;
                    END IF;

                    SELECT count(*), coalesce(sum(CASE direction WHEN 'Debit' THEN amount_minor ELSE -amount_minor END), 0)
                    INTO line_count, difference
                    FROM postings
                    WHERE entry_id = checked_entry;

                    IF line_count < 2 OR difference <> 0 THEN
                        RAISE EXCEPTION 'journal entry % is not balanced: % lines, difference %',
                            checked_entry, line_count, difference
                            USING ERRCODE = 'check_violation';
                    END IF;
                    RETURN NULL;
                END $$;

                CREATE CONSTRAINT TRIGGER journal_entries_balanced
                    AFTER INSERT ON journal_entries DEFERRABLE INITIALLY DEFERRED
                    FOR EACH ROW EXECUTE FUNCTION assert_entry_balanced();

                CREATE CONSTRAINT TRIGGER postings_balanced
                    AFTER INSERT ON postings DEFERRABLE INITIALLY DEFERRED
                    FOR EACH ROW EXECUTE FUNCTION assert_entry_balanced();
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER postings_balanced ON postings;
                DROP TRIGGER journal_entries_balanced ON journal_entries;
                DROP FUNCTION assert_entry_balanced();
                DROP TRIGGER postings_append_only ON postings;
                DROP TRIGGER journal_entries_append_only ON journal_entries;
                DROP FUNCTION reject_change();
                """);
        }
    }
}
