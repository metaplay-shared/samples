using System.Globalization;
using WebClientBase.Services;

namespace WebClient.Services;

/// <summary>
/// The game's own number settings in the query the page was loaded with (<see cref="StartPage.Query"/>), such as
/// <c>?speed=</c> and <c>?connectTimeout=</c>.
/// </summary>
public static class StartQuery
{
    /// <summary>
    /// The number <paramref name="name"/> is set to in the page's query, or null when its value is no finite number that
    /// <paramref name="isValid"/> accepts.
    /// </summary>
    public static double? ReadNumber(string name, Func<double, bool> isValid)
        => double.TryParse(StartPage.Query.Get(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
           && double.IsFinite(value) && isValid(value)
            ? value
            : null;
}
