namespace SsayCare.Safety.Journal;

/// <summary>Sıralı, yalnızca ileri migration betikleri. Var olan betik asla değiştirilmez; yenisi eklenir.</summary>
internal static class JournalSchema
{
    public static IReadOnlyList<string> Migrations { get; } =
    [
        """
        CREATE TABLE changesets (
            id            TEXT    NOT NULL PRIMARY KEY,
            action_id     TEXT    NOT NULL,
            analysis_id   TEXT    NOT NULL,
            scope         TEXT    NOT NULL,
            initiated_by  TEXT    NOT NULL,
            started_at    TEXT    NOT NULL,
            completed_at  TEXT    NULL,
            outcome       TEXT    NULL
        );
        CREATE TABLE entries (
            id            INTEGER NOT NULL PRIMARY KEY AUTOINCREMENT,
            changeset_id  TEXT    NOT NULL REFERENCES changesets(id),
            sequence      INTEGER NOT NULL,
            record_json   TEXT    NOT NULL,
            state         TEXT    NOT NULL,
            prepared_at   TEXT    NOT NULL,
            completed_at  TEXT    NULL,
            error         TEXT    NULL,
            UNIQUE (changeset_id, sequence)
        );
        CREATE INDEX ix_changesets_open ON changesets(completed_at);
        """,
    ];
}
