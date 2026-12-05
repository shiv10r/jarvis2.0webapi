using Jarvis.Agent.Tests;

PrimitiveTests.Run();
GrantTests.Run();
PolicyLoadTests.Run();

Console.WriteLine(Kit.Failed == 0 ? $"all passed ({Kit.Passed})" : $"{Kit.Failed} failed, {Kit.Passed} passed");
return Kit.Failed == 0 ? 0 : 1;
