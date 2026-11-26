using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Threading.Tasks;

namespace EmrTweak.Modules
{
    public sealed class DnsBenchmarkResult
    {
        public string Name { get; set; }
        public string Primary { get; set; }
        public string Secondary { get; set; }
        public double AvgMs { get; set; }
        public bool Reachable { get; set; }

        public DnsBenchmarkResult()
        {
            Name = string.Empty;
            Primary = string.Empty;
            Secondary = string.Empty;
            AvgMs = 9999.0;
            Reachable = false;
        }
    }

    public static class DnsBenchmarkEngine
    {
        private sealed class DnsProviderDef
        {
            public string Name;
            public string Primary;
            public string Secondary;

            public DnsProviderDef(string name, string primary, string secondary)
            {
                Name = name;
                Primary = primary;
                Secondary = secondary;
            }
        }

        private static readonly DnsProviderDef[] Providers = new DnsProviderDef[]
        {
            new DnsProviderDef("Cloudflare", "1.1.1.1", "1.0.0.1"),
            new DnsProviderDef("Google", "8.8.8.8", "8.8.4.4"),
            new DnsProviderDef("Quad9", "9.9.9.9", "149.112.112.112"),
            new DnsProviderDef("AdGuard", "94.140.14.14", "94.140.15.15"),
            new DnsProviderDef("OpenDNS", "208.67.222.222", "208.67.220.220")
        };

        private const int PingCount = 3;
        private const int TimeoutMs = 900;

        public static List<DnsBenchmarkResult> RunBenchmark()
        {
            Task<DnsBenchmarkResult>[] tasks = new Task<DnsBenchmarkResult>[Providers.Length];

            for (int i = 0; i < Providers.Length; i++)
            {
                DnsProviderDef provider = Providers[i];
                tasks[i] = Task.Factory.StartNew<DnsBenchmarkResult>(delegate()
                {
                    return MeasureProvider(provider);
                });
            }

            try
            {
                Task.WaitAll(tasks);
            }
            catch
            {
            }

            List<DnsBenchmarkResult> results = new List<DnsBenchmarkResult>();
            for (int i = 0; i < tasks.Length; i++)
            {
                if (tasks[i].Status == TaskStatus.RanToCompletion && tasks[i].Result != null)
                {
                    results.Add(tasks[i].Result);
                }
                else
                {
                    DnsBenchmarkResult fallback = new DnsBenchmarkResult();
                    fallback.Name = Providers[i].Name;
                    fallback.Primary = Providers[i].Primary;
                    fallback.Secondary = Providers[i].Secondary;
                    fallback.AvgMs = 9999.0;
                    fallback.Reachable = false;
                    results.Add(fallback);
                }
            }

            results.Sort(delegate(DnsBenchmarkResult a, DnsBenchmarkResult b)
            {
                if (a.Reachable != b.Reachable)
                {
                    return a.Reachable ? -1 : 1;
                }
                int cmp = a.AvgMs.CompareTo(b.AvgMs);
                if (cmp != 0)
                {
                    return cmp;
                }
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            return results;
        }

        private static DnsBenchmarkResult MeasureProvider(DnsProviderDef provider)
        {
            DnsBenchmarkResult result = new DnsBenchmarkResult();
            result.Name = provider.Name;
            result.Primary = provider.Primary;
            result.Secondary = provider.Secondary;

            long totalMs = 0;
            int successCount = 0;

            using (Ping ping = new Ping())
            {
                for (int attempt = 0; attempt < PingCount; attempt++)
                {
                    try
                    {
                        PingReply reply = ping.Send(provider.Primary, TimeoutMs);
                        if (reply != null && reply.Status == IPStatus.Success)
                        {
                            totalMs += reply.RoundtripTime;
                            successCount++;
                        }
                    }
                    catch
                    {
                    }
                }
            }

            if (successCount > 0)
            {
                result.Reachable = true;
                result.AvgMs = Math.Round((double)totalMs / successCount, 1);
            }
            else
            {
                result.Reachable = false;
                result.AvgMs = 9999.0;
            }

            return result;
        }
    }
}
