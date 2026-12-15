using System.Globalization;
using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.Session;
using WebClientBase.Services;

namespace WebClient.Services;

/// <summary>
/// For development and testing: <c>?grant=carrot:2,tomato:3</c> in the page URL gives the player those items, with the
/// development-only action <see cref="PlayerDevGrantItems"/>.
/// It runs once per page load, when the first session starts.
/// The E2E suite uses it to hand a player produce without growing it.
/// It does nothing where the player may not run development actions; the server would refuse the action there anyway.
/// </summary>
static class DevGrantFromUrl
{
    static bool _done;

    /// <summary>Grants what the page URL asks for, if it asks for anything and this is the page's first session.</summary>
    public static void RunOnce(MetaplaySession session, PlayerModel? player)
    {
        if (_done || player == null)
            return;
        _done = true;
        if (!player.CanRunDevelopmentActions)
            return;
        foreach ((ItemTypeId type, int count) in ParseQuery())
        {
            MetaActionResult result = session.PlayerContext.ExecuteAction(new PlayerDevGrantItems(type, count));
            Console.WriteLine($"[DevGrantFromUrl] Granting {count} x {type}: {result}");
        }
    }

    static List<(ItemTypeId, int)> ParseQuery()
    {
        List<(ItemTypeId, int)> grants = new List<(ItemTypeId, int)>();
        string? value = StartPage.Query.Get("grant");
        if (value == null)
            return grants;
        foreach (string entry in value.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            int colon = entry.IndexOf(':');
            if (colon > 0 && int.TryParse(entry[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int count))
                grants.Add((ItemTypeId.FromString(entry[..colon]), count));
        }
        return grants;
    }
}
