using Jarvis.Agent.Tests;

PrimitiveTests.Run();
GrantTests.Run();
PolicyLoadTests.Run();
CapTableTests.Run();
DeleteTableTests.Run();
OrderTests.Run();
LimitTests.Run();
RedTeamTests.Run();
LoaderTests.Run();
BoundaryTests.Run();
ReservationTests.Run();
CommandSecretTests.Run();

Console.WriteLine(Kit.Failed == 0 ? $"all passed ({Kit.Passed})" : $"{Kit.Failed} failed, {Kit.Passed} passed");
return Kit.Failed == 0 ? 0 : 1;
