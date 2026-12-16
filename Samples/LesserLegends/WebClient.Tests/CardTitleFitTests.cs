using WebClient.Components;

namespace WebClient.Tests;

/// <summary>
/// The size of a card's name on its masthead. It is picked from the name alone, so it is checked here with no browser;
/// <c>SoloBattleTests</c> checks that the names in a hand fit on the page.
/// </summary>
[TestFixture]
public class CardTitleFitTests
{
    static List<double> Words(string name) => name.Split(' ').Select(CardTitleFit.WordWidth).ToList();

    [Test]
    public void AShortName_TakesTheLargestSize()
    {
        Assert.That(CardTitleFit.FontSize("Keystone"), Is.EqualTo(CardTitleFit.MaxSize));
        Assert.That(CardTitleFit.FontSize("Door Slam"), Is.EqualTo(CardTitleFit.MaxSize));
    }

    [TestCase("Constellation Line")]
    [TestCase("North Wind's Shove")]
    [TestCase("Bring Down the Sky")]
    [TestCase("Between Two Gusts")]
    [TestCase("Stand Behind Me")]
    public void ALongName_FitsInTwoLines_WithNoWordWiderThanALine(string name)
    {
        double size = CardTitleFit.FontSize(name);
        Assert.That(size, Is.InRange(CardTitleFit.MinSize, CardTitleFit.MaxSize));
        Assert.That(CardTitleFit.LinesAt(Words(name), size), Is.LessThanOrEqualTo(2));
    }

    [Test]
    public void AWordTooWideForALine_ShrinksTheNameUntilTheWordFits()
    {
        // A made-up name whose first word no line holds at the largest size.
        const string name = "Thunderclapping Day";
        Assert.That(CardTitleFit.LinesAt(Words(name), CardTitleFit.MaxSize), Is.EqualTo(int.MaxValue));
        double size = CardTitleFit.FontSize(name);
        Assert.That(size, Is.LessThan(CardTitleFit.MaxSize));
        Assert.That(CardTitleFit.LinesAt(Words(name), size), Is.LessThanOrEqualTo(2));
    }

    [Test]
    public void ANameThatWouldTakeThreeLines_Shrinks()
    {
        const string name = "Bring Down the Sky and the Sea Below It";
        Assert.That(CardTitleFit.LinesAt(Words(name), CardTitleFit.MaxSize), Is.GreaterThan(2));
        Assert.That(CardTitleFit.LinesAt(Words(name), CardTitleFit.FontSize(name)), Is.LessThanOrEqualTo(2));
    }

    [Test]
    public void ALongerName_IsNeverLarger()
    {
        string name = "Sky";
        double size = CardTitleFit.FontSize(name);
        foreach (string word in new[] { "Falls", "On", "Everyone", "Standing", "Underneath" })
        {
            name += " " + word;
            double next = CardTitleFit.FontSize(name);
            Assert.That(next, Is.LessThanOrEqualTo(size), name);
            size = next;
        }
    }

    [Test]
    public void ANameTooLongForAnySize_TakesTheSmallest()
        => Assert.That(CardTitleFit.FontSize("Supercalifragilisticexpialidocious Indeed"), Is.EqualTo(CardTitleFit.MinSize));
}
