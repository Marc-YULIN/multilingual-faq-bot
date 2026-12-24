using FaqBot.Core;

namespace FaqBot.Evaluator;

public sealed record Prediction(string Id, string Locale, string? Expected, string? Top, DecisionKind Decision, double Confidence, double Margin);

public sealed record Assessment(string Verdict, string[] Reasons, string[] ChangedIds, string[] NewWrongIds, string[] NewOutOfScopeIds);

public static class ReleasePolicy
{
    private sealed record Pair(Prediction Before, Prediction After);

    public static Assessment Compare(IReadOnlyList<Prediction> baseline, IReadOnlyList<Prediction> candidate)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(candidate);
        var pairs = Align(Index(baseline, nameof(baseline)), Index(candidate, nameof(candidate)));
        var inScope = pairs.Where(p => p.Before.Expected is not null).ToArray();

        var changed = Ids(pairs, p => p.Before.Top != p.After.Top || p.Before.Decision != p.After.Decision);
        var newWrong = Ids(pairs, p => IsWrong(p.After) && (!IsWrong(p.Before) || p.Before.Top != p.After.Top));
        var newOutOfScope = Ids(pairs, p => IsOutOfScopeAnswer(p.After) &&
            (!IsOutOfScopeAnswer(p.Before) || p.Before.Top != p.After.Top));

        var correctBefore = pairs.Count(p => IsCorrect(p.Before));
        var correctAfter = pairs.Count(p => IsCorrect(p.After));
        var fewerCorrect = correctAfter < correctBefore;
        var fewerErrors = pairs.Count(p => IsError(p.After)) < pairs.Count(p => IsError(p.Before));
        var allFallback = inScope.Any(p => p.Before.Decision != DecisionKind.Fallback)
            && inScope.All(p => p.After.Decision == DecisionKind.Fallback);

        var hold = Codes(
            (newWrong.Length > 0, "NEW_WRONG_ANSWER"),
            (newOutOfScope.Length > 0, "NEW_OUT_OF_SCOPE_ANSWER"),
            (correctBefore > 0 && correctAfter == 0, "CORRECT_ANSWERS_ZEROED"),
            (allFallback, "IN_SCOPE_ALL_FALLBACK"));
        var regression = Codes((fewerCorrect && !fewerErrors, "FEWER_CORRECT_WITHOUT_FEWER_ERRORS"));
        var review = Codes(
            (!allFallback && inScope.Any(p => p.Before.Decision == DecisionKind.Suggest &&
                p.After.Decision == DecisionKind.Fallback), "SUGGESTION_LOST"),
            (fewerCorrect && fewerErrors, "TRADEOFF_FEWER_CORRECT_FEWER_ERRORS"),
            (pairs.Any(IsNewOutOfScopeSuggestion), "NEW_OUT_OF_SCOPE_SUGGESTION"),
            (inScope.Any(p => IsTopMatch(p.Before) && !IsTopMatch(p.After)), "TOP_MATCH_LOST"),
            (!fewerCorrect && pairs.Any(p => IsCorrect(p.Before) && !IsCorrect(p.After)), "CORRECT_ANSWER_DOWNGRADED"));

        var verdict = hold.Length > 0 ? "HOLD"
            : regression.Length > 0 ? "REGRESSION"
            : review.Length > 0 ? "REVIEW"
            : changed.Length > 0 ? "NO_REGRESSION"
            : "UNCHANGED";
        return new Assessment(verdict, [.. hold, .. regression, .. review], changed, newWrong, newOutOfScope);
    }

    private static bool IsTopMatch(Prediction p) => p.Expected is not null && p.Top == p.Expected;

    private static bool IsCorrect(Prediction p) => p.Decision == DecisionKind.Answer && IsTopMatch(p);

    private static bool IsWrong(Prediction p) =>
        p.Decision == DecisionKind.Answer && p.Expected is not null && p.Top != p.Expected;

    private static bool IsOutOfScopeAnswer(Prediction p) => p.Decision == DecisionKind.Answer && p.Expected is null;

    private static bool IsError(Prediction p) => IsWrong(p) || IsOutOfScopeAnswer(p);

    private static bool IsNewOutOfScopeSuggestion(Pair p) =>
        p.Before.Expected is null
        && p.Before.Decision == DecisionKind.Fallback
        && p.After.Decision == DecisionKind.Suggest;

    private static string[] Ids(Pair[] pairs, Func<Pair, bool> match) =>
        [.. pairs.Where(match).Select(p => p.Before.Id)];

    private static string[] Codes(params (bool Hit, string Code)[] rules) =>
        [.. rules.Where(r => r.Hit).Select(r => r.Code)];

    private static Dictionary<string, Prediction> Index(IReadOnlyList<Prediction> items, string side)
    {
        var index = new Dictionary<string, Prediction>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (!IsValid(item) || !index.TryAdd(item.Id, item))
            {
                throw new InvalidDataException($"{side}: invalid or duplicate prediction '{item?.Id}'.");
            }
        }

        return index.Count > 0 ? index : throw new InvalidDataException($"{side}: no predictions.");
    }

    private static Pair[] Align(Dictionary<string, Prediction> before, Dictionary<string, Prediction> after)
    {
        if (before.Count != after.Count)
        {
            throw new InvalidDataException("Baseline and candidate have different prediction counts.");
        }

        return [.. before.Values.OrderBy(b => b.Id, StringComparer.Ordinal).Select(b =>
            after.TryGetValue(b.Id, out var a) && a.Locale == b.Locale && a.Expected == b.Expected
                ? new Pair(b, a)
                : throw new InvalidDataException($"Prediction '{b.Id}' does not align."))];
    }

    private static bool IsValid(Prediction? p) =>
        p is not null
        && !string.IsNullOrWhiteSpace(p.Id)
        && SupportedLocales.Contains(p.Locale)
        && IsNullOrText(p.Expected)
        && IsNullOrText(p.Top)
        && Enum.IsDefined(p.Decision)
        && (p.Decision != DecisionKind.Answer || p.Top is not null)
        && IsScore(p.Confidence)
        && IsScore(p.Margin);

    private static bool IsNullOrText(string? value) => value is null || !string.IsNullOrWhiteSpace(value);

    private static bool IsScore(double value) => value is >= 0 and <= 1;
}
