using Game.Server.Player;
using NUnit.Framework;
using System;

namespace Game.Server.Tests
{
    /// <summary>The name a new player gets before choosing one.</summary>
    [TestFixture]
    public class GuestNamesTests
    {
        [Test]
        public void GuestName_IsGuestAndANumber()
        {
            Random random = new Random(1234);
            for (int i = 0; i < 100; i++)
                Assert.That(GuestNames.Random(random), Does.Match(@"^Guest \d{1,5}$"));
        }
    }
}
