using Jarvis.AgentLoop.Helpers;

namespace Jarvis.AgentLoop.Tests;

/// <summary>Speech-to-text filler is dropped; real speech is kept. Returns the number of failures.</summary>
internal static class TranscriptFilterTests
{
    public static Task<int> Run()
    {
        var failed = 0;
        void T(string name, string? input, string want)
        {
            var got = TranscriptFilter.Clean(input);
            if (got == want) Console.WriteLine($"PASS helpers: {name}");
            else { failed++; Console.WriteLine($"FAIL helpers: {name}: want \"{want}\", got \"{got}\""); }
        }

        T("thanks for watching is dropped", "  Thanks for watching. ", "");
        T("thank you for watching is dropped", "Thank you for watching", "");
        T("amara credit is dropped", "Subtitles by the Amara.org community", "");
        T("a lone filler word is dropped", "you", "");
        T("real speech is unchanged", "run the tests", "run the tests");
        T("a single character is dropped", "a", "");
        T("null is empty", null, "");
        T("five repeats in a row are dropped", "no no no no no", "");
        T("four repeats are kept", "no no no no", "no no no no");
        T("only an exact filler match is dropped", "Thank you for watching the demo", "Thank you for watching the demo");
        T("non-English text is kept", "हो गया", "हो गया");
        return Task.FromResult(failed);
    }
}
