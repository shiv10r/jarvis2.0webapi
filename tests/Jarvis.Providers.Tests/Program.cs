using Jarvis.Providers.Tests;

await MockProviderTests.Run();
await RouterTests.Run();
await UsageTests.Run();
Console.WriteLine($"{Check.Passed} passed, {Check.Failed} failed");
return Check.Failed == 0 ? 0 : 1;
