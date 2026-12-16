using WebClientBase.Services;

namespace WebClient.Tests;

/// <summary>Tests for WebClientBase's <see cref="QueryParameters"/>.</summary>
[TestFixture]
public class QueryParametersTests
{
    [Test]
    public void AValue_IsUnescaped()
    {
        Assert.That(QueryParameters.Parse("?name=a%20b").Get("name"), Is.EqualTo("a b"));
    }

    [Test]
    public void AParameterWithoutAValue_IsPresentWithNoValue()
    {
        QueryParameters query = QueryParameters.Parse("?offline&beat=&wsPort=9380");

        Assert.That(query.Has("offline"), Is.True);
        Assert.That(query.Get("offline"), Is.Null);
        Assert.That(query.Get("beat"), Is.Null);
        Assert.That(query.Get("wsPort"), Is.EqualTo("9380"));
    }

    [Test]
    public void AnAbsentParameter_IsNull()
    {
        QueryParameters query = QueryParameters.Parse("offline");

        Assert.That(query.Has("beat"), Is.False);
        Assert.That(query.Get("beat"), Is.Null);
        Assert.That(QueryParameters.Parse(null).Get("beat"), Is.Null);
    }

    [Test]
    public void NamesMatchExactly()
    {
        Assert.That(QueryParameters.Parse("?Beat=5").Get("beat"), Is.Null);
    }

    [Test]
    public void ARepeatedParameter_GetsTheFirstValue_AndHasAnyOfThem()
    {
        QueryParameters query = QueryParameters.Parse("?dev=shield&dev=ranks");

        Assert.That(query.Get("dev"), Is.EqualTo("shield"));
        Assert.That(query.Has("dev", "ranks"), Is.True);
        Assert.That(query.Has("dev", "gift"), Is.False);
    }

    [TestCase("200", 200)]
    [TestCase("0", 0)]
    [TestCase("-1", null)]
    [TestCase("+5", null)]
    [TestCase("1.5", null)]
    [TestCase("fast", null)]
    [TestCase("", null)]
    public void ANonNegativeInt_ParsesOnlyAWholeNumberOfZeroOrMore(string value, int? expected)
    {
        Assert.That(QueryParameters.Parse($"?beat={value}").GetNonNegativeInt("beat"), Is.EqualTo(expected));
    }
}
