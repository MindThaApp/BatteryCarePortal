using Portal.Core.Battery;

namespace BatteryCarePortal;

/// <summary>Glue between the tips rules and the screens: picks today's tip and words it from the resource strings.</summary>
internal static class TipsView
{
    /// <summary>Today's tip, or null. Reads history and settings, records a new pick in tips.json. Never throws.</summary>
    public static TipRecord? Current(TipsStore store, BatteryHistoryLogger history, BatterySettings settings, DateTimeOffset now)
    {
        try
        {
            if (store.Load().Mode == TipsMode.Off) return null;
            IReadOnlyList<BatteryHistoryEntry> samples = history.Read(now.AddDays(-TipsEngine.WindowDays), now);
            IReadOnlyList<Tip> candidates = TipsEngine.Evaluate(samples, settings);
            TipRecord? picked = null;
            store.Update(state => picked = TipsPicker.Pick(state, candidates, now));
            return picked;
        }
        catch (Exception) { return null; }
    }

    public static string Sentence(TipRecord tip) => Format("TipText", tip);

    public static string Why(TipRecord tip) => Format("TipWhy", tip);

    private static string Format(string prefix, TipRecord tip) =>
        string.Format(Strings.Get(prefix + tip.Family), tip.A, tip.B);
}
