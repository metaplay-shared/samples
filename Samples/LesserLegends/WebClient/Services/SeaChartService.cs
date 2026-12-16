using Game.Logic;
using Metaplay.Core;

namespace WebClient.Services;

/// <summary>
/// The Sea Chart as this client holds it: every online player's ship and every running battle. It is read only.
/// The session holds the chart from its start, and offline mode and a session that lost the chart have none.
/// </summary>
public class SeaChartService : ISeaChartModelClientListener
{
    SeaChartClientContext _context;

    /// <summary>The chart changed, was attached or was detached: repaint.</summary>
    public event Action OnChanged;

    public bool IsAttached => _context != null;

    /// <summary>The replicated chart, or null when this client holds none.</summary>
    public SeaChartModel Model => _context?.CommittedModel;

    /// <summary>
    /// The chart's clock now, to count down to the chart's times such as <see cref="ChartShip.SearchEndsAt"/>. It is
    /// the device's clock when no chart is attached.
    /// </summary>
    public MetaTime Now => _context?.ModelNow ?? MetaTime.Now;

    internal void OnAttached(SeaChartClientContext context)
    {
        _context = context;
        context.CommittedModel.ClientListener = this;
        OnChanged?.Invoke();
    }

    internal void OnDetached(SeaChartClientContext context)
    {
        if (_context != context)
            return;
        _context = null;
        OnChanged?.Invoke();
    }

    void ISeaChartModelClientListener.OnChartChanged() => OnChanged?.Invoke();
}
