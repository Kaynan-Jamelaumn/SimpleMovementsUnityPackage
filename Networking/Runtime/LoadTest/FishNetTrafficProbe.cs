#if SM_LOADTEST && FISHNET
using FishNet.Managing;
using UnityEngine;

namespace GameNet.LoadTest
{
    /// <summary>
    /// The one adapter between the kit and Fish-Net's traffic statistics. IT IS OFF BY DEFAULT because the one line that names the statistics object could not be compiled against Fish-Net here (the API is not in the type-check stubs and was written from
    /// memory of Fish-Net 4): a human must verify it in the Editor, then add the scripting define <c>SM_LOADTEST_FISHNET_STATS</c> next to SM_LOADTEST. Until then the probe says "unavailable" and every bandwidth number in the report is null.
    /// <para>Even when it is on it only counts REAL clients that are connected to the server under test: the kit's bots have no connection, so nothing is sent to them. The only other network numbers in this repository are the
    /// output-budget refusal counters of <see cref="NetPayloadBudget"/>, which the runner copies into the sidecar report as they are.</para>
    /// </summary>
    public sealed class FishNetTrafficProbe : ITrafficProbe
    {
        private readonly NetworkManager manager;
        private long inBytes, outBytes, lastIn, lastOut;
        private double lastAt = -1;

        public string Why { get; private set; } = "";

        public FishNetTrafficProbe(NetworkManager manager)
        {
            this.manager = manager;
#if SM_LOADTEST_FISHNET_STATS
            Attach();
#else
            Why = "Fish-Net traffic statistics are not wired in (define SM_LOADTEST_FISHNET_STATS after verifying FishNetTrafficProbe.Attach), and the kit's bots have no connection, so nothing is sent to them";
#endif
        }

#if SM_LOADTEST_FISHNET_STATS
        private void Attach()
        {
            if (manager == null)
            {
                Why = "no NetworkManager";
                return;
            }
            // >>> HUMAN: VERIFY THIS ONE LINE against the Fish-Net 4 you have installed. It must give the object that raises OnServerNetworkTraffic once per update interval.
            var stats = manager.StatisticsManager.NetworkTraffic;
            stats.UpdateServer = true;
            stats.OnServerNetworkTraffic += OnServerTraffic;
        }

        private void OnServerTraffic(FishNet.Managing.Statistic.ServerNetworkTraffic t)
        {
            // the byte counts may be ulong, long or int depending on the Fish-Net version: an explicit unchecked cast compiles for all of them (VERIFY the field names against your Fish-Net 4)
            inBytes += unchecked((long)t.FromClientsBytes);
            outBytes += unchecked((long)t.ToClientsBytes);
        }
#endif

        public bool TryRead(out double bytesInPerSecond, out double bytesOutPerSecond)
        {
            bytesInPerSecond = 0;
            bytesOutPerSecond = 0;
            if (Why.Length > 0)
                return false;
            double now = Time.unscaledTimeAsDouble;
            bool have = lastAt >= 0 && now > lastAt;
            if (have)
            {
                bytesInPerSecond = (inBytes - lastIn) / (now - lastAt);
                bytesOutPerSecond = (outBytes - lastOut) / (now - lastAt);
            }
            lastIn = inBytes;
            lastOut = outBytes;
            lastAt = now;
            return have;
        }
    }
}
#endif
