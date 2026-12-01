using Jarvis.AgentLoop.Helpers;

namespace Jarvis.AgentLoop.Tests;

internal static class TranscriptFilterTests
{
    public static async Task<int> Run()
    {
        var failed = 0;
        async Task T(string name, Func<Task> body)
        {
            try { await body(); Console.WriteLine($"PASS helpers: {name}"); }
            catch (Exception e) { failed++; Console.WriteLine($"FAIL helpers: {name}: {e.Message}"); }
        }
        void Eq(string want, string got, string what) { if (want != got) throw new Exception($"{what}: want '{want}', got '{got}'"); }

        await T("thanks for watching is dropped", () =>
        {
            Eq("", TranscriptFilter.Clean("  Thanks for watching. "), "with trailing dot");
            Eq("", TranscriptFilter.Clean("thanks for watching"), "exact");
            return Task.CompletedTask;
        });

        await T("thank you for watching is dropped", () =>
        {
            Eq("", TranscriptFilter.Clean("Thank you for watching, "), "with trailing comma");
            return Task.CompletedTask;
        });

        await T("amara credit is dropped", () =>
        {
            Eq("", TranscriptFilter.Clean("  Subtitles by the Amara.org community... "), "credit");
            return Task.CompletedTask;
        });

        await T("a lone filler word is dropped", () =>
        {
            Eq("", TranscriptFilter.Clean("you"), "you");
            Eq("", TranscriptFilter.Clean(" BYE.. "), "bye");
            return Task.CompletedTask;
        });

        await T("real speech is unchanged", () =>
        {
            Eq("run the tests", TranscriptFilter.Clean("  run the tests  "), "trim only");
            return Task.CompletedTask;
        });

        await T("a single character is dropped", () =>
        {
            Eq("", TranscriptFilter.Clean("a"), "one char");
            Eq("", TranscriptFilter.Clean("  x  "), "one trimmed char");
            return Task.CompletedTask;
        });

        await T("five repeats in a row are dropped", () =>
        {
            Eq("", TranscriptFilter.Clean("no no no no no"), "five");
            Eq("", TranscriptFilter.Clean("NO no No no no"), "case-insensitive");
            return Task.CompletedTask;
        });

        await T("four repeats are kept", () =>
        {
            Eq("no no no no", TranscriptFilter.Clean("no no no no"), "four");
            return Task.CompletedTask;
        });

        await T("only an exact filler match is dropped", () =>
        {
            Eq("Thank you for watching the demo", TranscriptFilter.Clean("Thank you for watching the demo"), "longer phrase");
            return Task.CompletedTask;
        });

        await T("non-English text is kept", () =>
        {
            Eq("हो गया", TranscriptFilter.Clean("हो गया"), "Hindi");
            return Task.CompletedTask;
        });

        await T("null is empty", () =>
        {
            Eq("", TranscriptFilter.Clean(null), "null");
            return Task.CompletedTask;
        });

        return failed;
    }
}
