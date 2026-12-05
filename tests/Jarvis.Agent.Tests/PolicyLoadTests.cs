using Jarvis.Agent.Policy;
using static Jarvis.Agent.Tests.Kit;

namespace Jarvis.Agent.Tests;

static class PolicyLoadTests
{
    public static void Run()
    {
        T("policy.json loads and carries a version", () =>
        {
            var c = Config.Value;
            True(c.Version.Length > 0 && c.DeletePolicy == "layered" && c.Sha256.Length == 64, "version, delete policy, hash");
        });
        T("policy.json registers every tool the contract names", () =>
        {
            var names = ("fs.read fs.list fs.write fs.patch fs.delete shell.run test.run build.run search.code docs.search git.status git.diff "
                + "git.commit git.push pr.open pkg.install net.fetch web.fetch web.search browser.open browser.act ask.user plan.create agent.spawn "
                + "mail.search mail.draft mail.send calendar.list calendar.add handoff.prepare host.read host.exec").Split(' ');
            True(names.Length == 32, "31 contract tools plus docs.search");
            foreach (var n in names) True(Config.Value.Tools.ContainsKey(n), "missing " + n);
            True(Config.Value.Tools.Count == names.Length, "unexpected extra tool");
        });
    }
}
