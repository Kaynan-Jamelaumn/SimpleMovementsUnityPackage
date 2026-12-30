Golden Stage 1 fixtures (schema 1)
===================================

Real databases written by the STAGE 1 code (the persistence sources as shipped before the v2 work: Networking/Core/Persistence/Data/*.cs at the Stage 1 baseline),
never by hand and never by the v2 code. The v2 migration tests open COPIES of them (they are never changed in place) and prove that nothing is lost, that password
hashes still verify, and that leases and tickets survive or are voided safely.

  localfile-wal-only/        a local-file folder with the write-ahead log only (wal-1.log, never compacted)
  localfile-snapshot-wal/    a local-file folder with snapshot.bin AND the log that follows it (wal-18.log)
  sqlite/characters.db       the SQLite provider's file
  postgres/stage1.sql        the PostgreSQL provider's tables and rows as a plain pg_dump (--inserts --no-owner --no-privileges); the tests apply it to the
                             PostgreSQL test database (SM_TEST_POSTGRES)
  *.manifest                 what the tests expect to find, one fact per line (see its first line)
  Generator/Program.cs.txt   the program that made them (a console project whose only sources are the Stage 1 Data/*.cs files and this file renamed Program.cs).

All four hold the same story, at the virtual time T0 = 1,800,000,000,000 ms:
  * accounts alice, bob, carol (banned: "cheating"), dave (never played); every password hash is the Stage 1 default, PBKDF2-SHA256 with 120,000 iterations;
  * characters: Aria (played now: a LIVE lease on city-1 generation 1), Zoe O'Neil (released), Old Hero (deleted), Bryn (a hand-off ticket to dungeon-1 / dungeon:7 in
    progress: InTransit), Void Walker (a lease from generation 1 of dungeon-1, which restarted: VOID), Cleo (handed to dungeon-1 generation 2 and accepted: the last
    transfer id is set), "Maria" / "Maria" with a Cyrillic a / "Bill" / "Bi1l" (names that are different to Stage 1 and the same to the v2 skeleton: collisions to report);
  * hosts city-1 (generation 1) and dungeon-1 (generation 2), an audit trail, no history (Stage 1 had none).

To make them again: copy the Stage 1 sources and Program.cs.txt (as Program.cs) into a net8.0 console project that references Npgsql and Microsoft.Data.Sqlite, run it with
an output folder and an empty PostgreSQL database's connection string, then run `pg_dump --inserts --column-inserts --no-owner --no-privileges --no-comments` on that
database (and delete the \restrict lines newer pg_dump versions add). The random ids differ every time, so regenerating means committing the manifests too.
