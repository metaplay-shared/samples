using Metaplay.Core;
using NUnit.Framework;
using System.Collections.Generic;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of <see cref="WorldNameGenerator"/>, which names new worlds from word parts, and trims and checks the names that operators
    /// give worlds.
    /// </summary>
    [TestFixture]
    public class WorldNameGeneratorTests
    {
        static readonly string[] Starts = { "Fern", "Moss", "Stone" };
        static readonly string[] Ends   = { "hollow", "vale" };

        static string Generate(ulong seed) => WorldNameGenerator.Generate(Starts, Ends, RandomPCG.CreateFromSeed(seed));

        [Test]
        public void Name_IsAStartFollowedByAnEnd()
        {
            string name = Generate(seed: 1);

            Assert.That(new[] { "Fernhollow", "Fernvale", "Mosshollow", "Mossvale", "Stonehollow", "Stonevale" }, Does.Contain(name));
        }

        [Test]
        public void SameSeed_GivesTheSameName_AndSeedsDiffer()
        {
            Assert.That(Generate(seed: 7), Is.EqualTo(Generate(seed: 7)));

            HashSet<string> names = new HashSet<string>();
            for (ulong seed = 0; seed < 50; seed++)
                names.Add(Generate(seed));
            Assert.That(names.Count, Is.GreaterThan(1), "the seed makes no difference to the name");
        }

        [Test]
        public void NoParts_IsAnError()
        {
            Assert.That(() => WorldNameGenerator.Generate(new string[0], Ends, RandomPCG.CreateFromSeed(1)), Throws.ArgumentException);
            Assert.That(() => WorldNameGenerator.Generate(Starts, new string[0], RandomPCG.CreateFromSeed(1)), Throws.ArgumentException);
        }

        [TestCase("Fernhollow", "Fernhollow")]
        [TestCase("  Old   Mill\tPond ", "Old   Mill\tPond")]
        [TestCase("Ådal \U0001F332", "Ådal \U0001F332")]
        public void AGivenName_IsTrimmed(string input, string expected)
        {
            Assert.That(WorldNameGenerator.TryTrimGivenName(input, out string error), Is.EqualTo(expected));
            Assert.That(error, Is.Null);
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("   \t\n ")]
        public void AnEmptyGivenName_MeansAGeneratedOne(string input)
        {
            Assert.That(WorldNameGenerator.TryTrimGivenName(input, out string error), Is.Null);
            Assert.That(error, Is.Null);
        }

        [Test]
        public void AGivenName_LongerThanTheLimit_IsRefused()
        {
            string longest = new string('a', WorldNameGenerator.MaxNameLength);
            Assert.That(WorldNameGenerator.TryTrimGivenName(longest, out _), Is.EqualTo(longest));
            Assert.That(WorldNameGenerator.TryTrimGivenName($"  {longest}  ", out _), Is.EqualTo(longest), "the whitespace at either end doesn't count");
            Assert.That(WorldNameGenerator.TryTrimGivenName(longest + "a", out string error), Is.Null);
            Assert.That(error, Does.Contain("at most"));
        }
    }
}
