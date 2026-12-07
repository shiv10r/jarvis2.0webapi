using System.Text;
using Jarvis.AgentLoop.Tools;

namespace Jarvis.AgentLoop.Tests;

internal static class WriteLedgerTests
{
    private static byte[] B(string s) => Encoding.UTF8.GetBytes(s);

    public static Task<int> Run()
    {
        var failed = 0;
        void T(string name, Action body)
        {
            try { body(); Console.WriteLine($"PASS ledger: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL ledger: {name}: {e.Message}"); }
        }
        static void True(bool v, string what) { if (!v) throw new Exception(what); }

        T("a file is recognised only while it holds exactly what Jarvis wrote", () =>
        {
            var l = new WriteLedger();
            l.Record(@"C:\ws", "app/index.html", B("<h1>one</h1>"));
            True(l.Unchanged(@"C:\ws", "app/index.html", B("<h1>one</h1>")), "unchanged file not recognised");
            True(!l.Unchanged(@"C:\ws", "app/index.html", B("<h1>one</h1> edited")), "an edited file was recognised");
            True(!l.Unchanged(@"C:\ws", "app/other.html", B("<h1>one</h1>")), "another path was recognised");
            True(!l.Unchanged(@"C:\other", "app/index.html", B("<h1>one</h1>")), "another workspace was recognised");
            True(l.Unchanged(@"c:\WS", "APP/Index.html", B("<h1>one</h1>")), "case differences must not matter on this file system");
        });

        T("a newer write replaces the older fingerprint", () =>
        {
            var l = new WriteLedger();
            l.Record("/ws", "a.html", B("v1"));
            l.Record("/ws", "a.html", B("v2"));
            True(!l.Unchanged("/ws", "a.html", B("v1")) && l.Unchanged("/ws", "a.html", B("v2")), "latest not kept");
        });

        T("it survives a restart when a folder is given, and a damaged file is ignored", () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "jarvis-ledger-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                new WriteLedger(dir).Record("/ws", "a.html", B("kept"));
                True(new WriteLedger(dir).Unchanged("/ws", "a.html", B("kept")), "lost after restart");
                File.WriteAllText(Path.Combine(dir, "written-files.json"), "{ not json");
                True(!new WriteLedger(dir).Unchanged("/ws", "a.html", B("kept")), "a damaged file was trusted");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        });

        T("an empty or blank folder setting means no folder: nothing throws", () =>
        {
            foreach (var blank in new[] { "", "   " })
            {
                var l = new WriteLedger(blank);
                l.Record("/ws", "a.html", B("x"));
                True(l.Unchanged("/ws", "a.html", B("x")), "memory copy not kept for '" + blank + "'");
            }
        });

        T("it forgets the oldest entries beyond its limit", () =>
        {
            var l = new WriteLedger(null, maxEntries: 3);
            for (var i = 0; i < 5; i++) l.Record("/ws", $"f{i}.html", B("x" + i));
            True(!l.Unchanged("/ws", "f0.html", B("x0")) && l.Unchanged("/ws", "f4.html", B("x4")), "wrong entries kept");
        });
        return Task.FromResult(failed);
    }
}
