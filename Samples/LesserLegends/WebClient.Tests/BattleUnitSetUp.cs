namespace WebClient.Tests.Battle;

/// <summary>
/// Sets up the SDK's core and the game config (<see cref="ClientGameConfig"/>) once, before the unit tests of client code
/// that runs on a battle, which are in this namespace. A run without them, such as one of only the browser tests, pays
/// nothing for it.
/// </summary>
[SetUpFixture]
public class BattleUnitSetUp
{
    [OneTimeSetUp]
    public static void SetUp() => _ = ClientGameConfig.Shared;
}
