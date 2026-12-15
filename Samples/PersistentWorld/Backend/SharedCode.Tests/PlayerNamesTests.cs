using Metaplay.Core;
using Metaplay.Core.Player;
using NUnit.Framework;

namespace Game.Logic.Tests
{
    /// <summary>Tests of <see cref="PlayerNames"/>, the rules for players' names, and of the SDK validator that applies them.</summary>
    [TestFixture]
    public class PlayerNamesTests
    {
        [TestCase("Al")]
        [TestCase("Guest 12345")]
        [TestCase("Mary Ann")]
        [TestCase("Åsa-Lotta O'Hara")]
        [TestCase("12345678901234567890")]
        [TestCase("🦊")]
        [TestCase("  Alice  ")]
        public void Check_AcceptsAName(string name)
        {
            Assert.That(PlayerNames.Check(name), Is.EqualTo(PlayerNameRefusal.None));
        }

        [TestCase(null,                    PlayerNameRefusal.TooShort)]
        [TestCase("",                      PlayerNameRefusal.TooShort)]
        [TestCase("A",                     PlayerNameRefusal.TooShort)]
        [TestCase("  A  ",                 PlayerNameRefusal.TooShort)]
        [TestCase("123456789012345678901", PlayerNameRefusal.TooLong)]
        public void Check_RefusesAName(string name, PlayerNameRefusal expected)
        {
            Assert.That(PlayerNames.Check(name), Is.EqualTo(expected));
        }

        [Test]
        public void Check_CountsUtf16Units()
        {
            string tenFoxes = string.Concat(System.Linq.Enumerable.Repeat("🦊", 10));
            Assert.That(tenFoxes.Length, Is.EqualTo(20));
            Assert.That(PlayerNames.Check(tenFoxes),        Is.EqualTo(PlayerNameRefusal.None));
            Assert.That(PlayerNames.Check(tenFoxes + "🦊"), Is.EqualTo(PlayerNameRefusal.TooLong));
        }

        [Test]
        public void TheSdkValidator_IsTheGames_AndAppliesTheRules()
        {
            PlayerRequirementsValidator validator = IntegrationRegistry.Get<PlayerRequirementsValidator>();

            Assert.That(validator, Is.InstanceOf<GamePlayerRequirementsValidator>());
            Assert.That(validator.MinPlayerNameLength, Is.EqualTo(PlayerNames.MinLength));
            Assert.That(validator.MaxPlayerNameLength, Is.EqualTo(PlayerNames.MaxLength));
            Assert.That(validator.ValidatePlayerName("Guest 12345"), Is.True);
            Assert.That(validator.ValidatePlayerName("Al"),          Is.True, "shorter than the SDK's default minimum of 5");
            Assert.That(validator.ValidatePlayerName("A"),           Is.False);
            Assert.That(validator.ValidatePlayerName(null),          Is.False);
        }

        /// <summary>
        /// The SDK stores a name exactly as it is sent, so the validator refuses a name with whitespace at either end rather than
        /// storing it.
        /// The game's client trims the name before it sends it.
        /// </summary>
        [TestCase(" Alice")]
        [TestCase("Alice ")]
        [TestCase("Alice\n")]
        public void TheSdkValidator_RefusesANameThatIsNotTrimmed(string name)
        {
            Assert.That(IntegrationRegistry.Get<PlayerRequirementsValidator>().ValidatePlayerName(name), Is.False);
        }
    }
}
