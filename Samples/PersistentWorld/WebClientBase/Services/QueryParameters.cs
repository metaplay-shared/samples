using System.Globalization;

namespace WebClientBase.Services;

/// <summary>
/// The parameters of a URL query, such as <see cref="StartPage.Query"/>. Names are case-sensitive. A parameter given
/// without a value, such as <c>?offline</c>, is found by <see cref="Has"/>, and <see cref="Get"/> gives null for it.
/// </summary>
public sealed class QueryParameters
{
    /// <summary>A query with no parameters.</summary>
    public static readonly QueryParameters Empty = new QueryParameters(Array.Empty<(string, string)>());

    private readonly (string Name, string Value)[] _parameters;

    private QueryParameters((string Name, string Value)[] parameters) => _parameters = parameters;

    /// <summary>Parse <paramref name="query"/>, with or without its leading <c>?</c>. Values are unescaped.</summary>
    public static QueryParameters Parse(string? query)
    {
        if (string.IsNullOrEmpty(query))
            return Empty;

        return new QueryParameters(query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(parameter =>
            {
                int equals = parameter.IndexOf('=');
                return equals < 0
                    ? (parameter, "")
                    : (parameter.Substring(0, equals), Uri.UnescapeDataString(parameter.Substring(equals + 1)));
            })
            .ToArray());
    }

    /// <summary>
    /// The value of the first parameter called <paramref name="name"/>, or null if there is none or it has no value.
    /// </summary>
    public string? Get(string name)
    {
        foreach ((string parameterName, string value) in _parameters)
        {
            if (parameterName == name)
                return value.Length > 0 ? value : null;
        }

        return null;
    }

    /// <summary>
    /// Whether the query has a parameter called <paramref name="name"/>, and when <paramref name="value"/> is given, one
    /// with that value: <c>Has("dev", "ranks")</c> is true for <c>?dev=shield&amp;dev=ranks</c>.
    /// </summary>
    public bool Has(string name, string? value = null) =>
        _parameters.Any(parameter => parameter.Name == name && (value == null || parameter.Value == value));

    /// <summary>
    /// The value of <paramref name="name"/> as a whole number of zero or more, or null if it is absent or is not one.
    /// Only digits are accepted, so <c>-1</c>, <c>+5</c> and <c>1.5</c> give null.
    /// </summary>
    public int? GetNonNegativeInt(string name) =>
        int.TryParse(Get(name), NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ? parsed : null;
}
