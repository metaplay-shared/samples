using Metaplay.Core;

// In the global namespace, so that it covers every test in the assembly.
[SetUpFixture]
public class TestSetUp
{
    [OneTimeSetUp]
    public void SetUp()
    {
        // Reading the baked globe needs the SDK's serializer for the client's types. The entry assembly of a test
        // run is the test host, so the integration is looked up from this assembly.
        if (!IntegrationAssembly.TryFindIntegration(typeof(TestSetUp).Assembly, out IntegrationAssembly root))
            throw new InvalidOperationException("ClientCore.Tests is not built with the Metaplay source generator.");
        MetaplayCore.Initialize(new[] { root }, init => init.ConfigureMetaSerialization("ClientCore.Tests", isMono: false));
    }
}
