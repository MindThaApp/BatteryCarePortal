namespace Portal.Core.Services;

/// <summary>Contrast check of a check run: when a main page counts as (nearly) empty.</summary>
public static class PageItemRule
{
    public const int Minimum = 5;

    /// <param name="items">The page's visible texts, icons and controls.</param>
    /// <param name="median">The median of the main pages.</param>
    /// <param name="oneSentenceAndOneButton">The page really shows one sentence and one button that works, which is all this state has.</param>
    public static bool TooFew(int items, double median, bool oneSentenceAndOneButton) =>
        items < Minimum || (!oneSentenceAndOneButton && items < median / 4);
}
