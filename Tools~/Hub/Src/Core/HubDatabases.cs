using System;
using GameNet.Persistence;

namespace GameNet.Hub
{
    /// <summary>
    /// Opens the database the hub serves from, the way the hub wants it: the game's section allow-list and size caps inside the provider (the hub enforces them first and the provider again), hand-offs that need the hub's secret hash, and every call behind a
    /// <see cref="PooledCharacterDatabase"/> (a per-call deadline shorter than the lease renewal, a circuit breaker per connection, bounded fair queues per node). The console app calls <see cref="Open"/> and hands the result to <see cref="HubCore"/>.
    /// </summary>
    public static class HubDatabases
    {
        /// <summary>The storage policy of a hub database: the allow-list of the game's sections, the default caps, and a secret hash on every hand-off.</summary>
        public static StoragePolicy StoragePolicyFor(SectionPolicy sections = null) => new StoragePolicy { Sections = sections ?? SectionPolicy.ForGame(), RequireTransferSecret = true };

        /// <summary>
        /// Opens the configured database behind a pool. The local-file database is ONE provider that owns its folder (it takes the folder's lock), so it gets a pool of one lane: the deadline, the breaker and the fair queue without a second instance.
        /// SQLite has ONE writer at a time: extra lanes would only replace the pool's fair queue by the file lock's unfair one (a writer that keeps losing the race waits out its deadline: a save that fails with "unavailable" on a healthy file), so it gets a pool of one lane too.
        /// PostgreSQL gets <see cref="HubConfig.DbLanes"/> independent providers, each with its own connection. The schema is only CHECKED (an older one is refused with a <see cref="DbSchemaException"/> that says to run the migration, a newer one too).
        /// Throws <see cref="DbSchemaException"/> as it is, and any other failure as a <see cref="HubStartException"/> whose text names the kind of failure and never the connection string.
        /// </summary>
        public static IHubDatabase Open(HubConfig config, HubSecrets secrets, SectionPolicy sections = null, Action<string> log = null)
        {
            if (config == null)
                throw new ArgumentNullException(nameof(config));
            StoragePolicy policy = StoragePolicyFor(sections);
            var pool = new PoolOptions { Lanes = config.DbLanes, OpDeadlineMs = config.Timing.DbOpDeadlineMs, BreakerFailures = config.Limits.BreakerFailures, BreakerOpenMs = config.Limits.BreakerOpenMs, BreakerJitterMs = config.Limits.BreakerJitterMs, Log = log };
            try
            {
                switch (config.DbKind)
                {
                    case HubDbKind.LocalFile:
                    {
                        if (string.IsNullOrEmpty(config.DbLocalFolder))
                            throw new HubStartException("db_local_folder is not set.");
                        LocalFileDatabase local = LocalFileDatabase.Open(config.DbLocalFolder, new LocalFileOptions { Policy = policy, Log = log });
                        pool.Lanes = 1;
                        try
                        {
                            return new PooledCharacterDatabase(i => local, pool, config.Timing.RenewMs);
                        }
                        catch
                        {
                            local.Dispose();
                            throw;
                        }
                    }
                    case HubDbKind.PostgreSql:
                    case HubDbKind.Sqlite:
                    {
                        string connection = secrets != null ? secrets.DbConnection : "";
                        if (string.IsNullOrEmpty(connection))
                            throw new HubStartException("The database connection (db_connection_file) holds no connection string.");
                        var options = new SqlOptions
                        {
                            Dialect = config.DbKind == HubDbKind.PostgreSql ? SqlDialectKind.PostgreSql : SqlDialectKind.Sqlite,
                            ConnectionString = connection,
                            Policy = policy,
                            Log = log,
                        };
                        if (config.DbKind == HubDbKind.Sqlite)
                            pool.Lanes = 1;
                        return new PooledCharacterDatabase(i => new SqlCharacterDatabase(options), pool, config.Timing.RenewMs);
                    }
                    default:
                        throw new HubStartException("db_kind is not one the hub can open.");
                }
            }
            catch (HubStartException)
            {
                throw;
            }
            catch (DbSchemaException)
            {
                throw; // its text says what to do ("run migrate"): it names versions, never a connection
            }
            catch (Exception e)
            {
                // the inner text may echo what the driver was given: only the KIND of failure is reported
                throw new HubStartException("The database could not be opened (" + e.GetType().Name + "). Check the database settings and that the database is reachable.");
            }
        }
    }
}
