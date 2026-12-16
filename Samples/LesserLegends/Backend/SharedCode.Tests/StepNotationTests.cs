using NUnit.Framework;
using System.Collections.Generic;

namespace Game.Logic.Tests
{
    /// <summary>The card step notation of the Cards sheet, as <see cref="ActionStep.TryParseList"/> reads it.</summary>
    [TestFixture]
    public class StepNotationTests
    {
        static List<ActionStep> Parse(string text)
        {
            bool ok = ActionStep.TryParseList(text, out List<ActionStep> steps, out string error);
            Assert.That(ok, Is.True, $"'{text}' did not parse: {error}");
            Assert.That(error, Is.Null);
            return steps;
        }

        static string ParseError(string text)
        {
            bool ok = ActionStep.TryParseList(text, out List<ActionStep> _, out string error);
            Assert.That(ok, Is.False, $"'{text}' parsed but should not");
            return error;
        }

        [Test]
        public void Move_HasDefaults()
        {
            ActionStep step = Parse("move 4")[0];
            Assert.That(step.Op, Is.EqualTo(StepOp.Move));
            Assert.That(step.Amount, Is.EqualTo(4));
            Assert.That(step.Jump, Is.False);
            Assert.That(step.Range, Is.EqualTo(1));
            Assert.That(step.Targets, Is.EqualTo(1));
            Assert.That(step.Push, Is.EqualTo(0));
            Assert.That(step.Area, Is.False);
        }

        [Test]
        public void Move_Jump()
        {
            Assert.That(Parse("move 3 jump")[0].Jump, Is.True);
        }

        [Test]
        public void Attack_EveryModifier()
        {
            ActionStep step = Parse("attack 2 range 3 targets 2 push 1")[0];
            Assert.That(step.Op, Is.EqualTo(StepOp.Attack));
            Assert.That(step.Amount, Is.EqualTo(2));
            Assert.That(step.Range, Is.EqualTo(3));
            Assert.That(step.Targets, Is.EqualTo(2));
            Assert.That(step.Push, Is.EqualTo(1));
            Assert.That(step.Area, Is.False);
        }

        [Test]
        public void Attack_Area()
        {
            ActionStep step = Parse("attack 4 area push 2")[0];
            Assert.That(step.Area, Is.True);
            Assert.That(step.Push, Is.EqualTo(2));
            Assert.That(step.Range, Is.EqualTo(1), "an area attack keeps the default range");
        }

        [Test]
        public void Attack_ModifiersInAnyOrder()
        {
            ActionStep step = Parse("attack 2 push 1 targets 2 range 3")[0];
            Assert.That(step.Range, Is.EqualTo(3));
            Assert.That(step.Targets, Is.EqualTo(2));
            Assert.That(step.Push, Is.EqualTo(1));
        }

        [Test]
        public void Heal_RangeZeroIsSelfOnly()
        {
            ActionStep step = Parse("heal 2 range 0")[0];
            Assert.That(step.Op, Is.EqualTo(StepOp.Heal));
            Assert.That(step.Amount, Is.EqualTo(2));
            Assert.That(step.Range, Is.EqualTo(0));
        }

        [Test]
        public void Steps_AreSeparatedBySemicolons_AndWhitespaceIsLoose()
        {
            List<ActionStep> steps = Parse("  move 4 ;attack   2 range 2;  heal 1 range 0 ");
            Assert.That(steps, Has.Count.EqualTo(3));
            Assert.That(steps[0].Op, Is.EqualTo(StepOp.Move));
            Assert.That(steps[1].Op, Is.EqualTo(StepOp.Attack));
            Assert.That(steps[1].Range, Is.EqualTo(2));
            Assert.That(steps[2].Op, Is.EqualTo(StepOp.Heal));
        }

        [TestCase(null,                     "the action is empty")]
        [TestCase("",                       "the action is empty")]
        [TestCase("   ",                    "the action is empty")]
        [TestCase("move",                   "step 'move' needs an op and an amount")]
        [TestCase("move 3;",                "step '' needs an op and an amount")]
        [TestCase("fly 3",                  "unknown op 'fly' (expected move, attack, heal, draw or shield)")]
        [TestCase("Move 3",                 "unknown op 'Move' (expected move, attack, heal, draw or shield)")]
        [TestCase("move three",             "amount 'three' is not a positive whole number")]
        [TestCase("attack 0",               "amount '0' is not a positive whole number")]
        [TestCase("attack -1",              "amount '-1' is not a positive whole number")]
        [TestCase("attack 2 range",         "'range' needs a whole number after it")]
        [TestCase("attack 2 range x",       "'range' needs a whole number after it")]
        [TestCase("attack 2 push -1",       "'push' needs a whole number after it")]
        [TestCase("attack 2 range 0",       "'range' on an attack step must be at least 1")]
        [TestCase("attack 2 targets 0",     "'targets' on an attack step must be at least 1")]
        [TestCase("move 3 range 2",         "'range' does not apply to a move step")]
        [TestCase("move 3 area",            "'area' does not apply to a move step")]
        [TestCase("attack 2 jump",          "'jump' does not apply to an attack step")]
        [TestCase("heal 2 targets 2",       "'targets' does not apply to a heal step")]
        [TestCase("heal 2 push 1",          "'push' does not apply to a heal step")]
        [TestCase("heal 2 area",            "'area' does not apply to a heal step")]
        [TestCase("attack 2 wobble",        "'wobble' does not apply to an attack step")]
        [TestCase("draw 1 range 2",         "'range' does not apply to a draw step")]
        [TestCase("shield 2 area",          "'area' does not apply to a shield step")]
        [TestCase("shield 0",               "amount '0' is not a positive whole number")]
        public void Errors_NameTheProblem(string text, string expected)
        {
            Assert.That(ParseError(text), Is.EqualTo(expected));
        }

        [Test]
        public void SelfOps_TakeOnlyAnAmount_AndNeedNoPick()
        {
            List<ActionStep> steps = Parse("draw 2; shield 3");
            Assert.That(steps.ConvertAll(step => (step.Op, step.Amount)), Is.EqualTo(new[] { (StepOp.Draw, 2), (StepOp.Shield, 3) }));
            Assert.That(steps.TrueForAll(step => !step.IsPicked), Is.True);
            Assert.That(Parse("attack 2 area")[0].IsPicked, Is.False, "an area attack hits everyone in reach");
            Assert.That(Parse("move 1; attack 1; heal 1").TrueForAll(step => step.IsPicked), Is.True);
        }

        [Test]
        public void EveryCardInTheShippedSheetParses()
        {
            // The build parses the sheet; this checks the parsed config holds steps for every card.
            SharedGameConfig config = TestGameConfig.LoadSharedAsync().GetAwaiter().GetResult();
            foreach (CardInfo card in config.Cards.Values)
                Assert.That(card.Steps, Is.Not.Empty, $"{card.Id}");
        }
    }
}
