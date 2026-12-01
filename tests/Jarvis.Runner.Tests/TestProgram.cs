namespace Jarvis.Runner.Tests;

public static class TestProgram
{
    public static async Task<int> Main(string[] args)
    {
        var suite = new Suite();
        EscapePathTests.Register(suite);
        if (OperatingSystem.IsWindows()) HardeningTests.Register(suite);
        return await suite.RunAsync(args.Length == 0 ? null : args[0]);
    }
}
