extern alias evaluator;

using FaqBot.Core;
using evaluator::FaqBot.Evaluator;

namespace FaqBot.Tests;

public sealed class ReleasePolicyTests
{
    [Fact]
    public void AllFallbackHoldsAndRestoringClears()
    {
        Prediction[] broken = [Missed("q1"), Missed("q2"), Outside("o1", DecisionKind.Fallback)];
        Verify("HOLD", "CORRECT_ANSWERS_ZEROED,IN_SCOPE_ALL_FALLBACK,FEWER_CORRECT_WITHOUT_FEWER_ERRORS", Healthy(), broken);
        Verify("UNCHANGED", "", Healthy(), Healthy());
    }

    [Fact]
    public void OutOfScopeAnswerHoldsAndRestoringClears()
    {
        Prediction[] broken = [Right("q1"), Right("q2"), Outside("o1", DecisionKind.Answer)];
        var result = Verify("HOLD", "NEW_OUT_OF_SCOPE_ANSWER", Healthy(), broken);
        Assert.Equal("o1", Join(result.NewOutOfScopeIds));
        Assert.Empty(Verify("UNCHANGED", "", Healthy(), Healthy()).NewOutOfScopeIds);
    }

    [Fact]
    public void FixingOneQuestionDoesNotOffsetNewError()
    {
        var wrong = Verify("HOLD", "NEW_WRONG_ANSWER,TOP_MATCH_LOST,CORRECT_ANSWER_DOWNGRADED",
            [Wrong("q1"), Right("q2")], [Right("q1"), Wrong("q2")]);
        Assert.Equal("q2", Join(wrong.NewWrongIds));

        var outside = Verify("HOLD", "NEW_OUT_OF_SCOPE_ANSWER",
            [Outside("o1", DecisionKind.Answer), Outside("o2", DecisionKind.Fallback)],
            [Outside("o1", DecisionKind.Fallback), Outside("o2", DecisionKind.Answer)]);
        Assert.Equal("o2", Join(outside.NewOutOfScopeIds));
    }

    [Fact]
    public void FewerCorrectWithFewerErrorsIsTradeoff()
    {
        const string reason = "TRADEOFF_FEWER_CORRECT_FEWER_ERRORS";
        Verify("REVIEW", reason,
            [Right("q1"), Right("q2"), Wrong("q3")],
            [Right("q1"), Suggested("q2"), Wrong("q3") with { Decision = DecisionKind.Suggest }]);
        Verify("REVIEW", reason,
            [Right("q1"), Right("q2"), Outside("o1", DecisionKind.Answer)],
            [Right("q1"), Suggested("q2"), Outside("o1", DecisionKind.Fallback)]);
    }

    [Fact]
    public void FewerCorrectWithoutFewerErrorsIsRegression() =>
        Verify("REGRESSION", "FEWER_CORRECT_WITHOUT_FEWER_ERRORS", Healthy(),
            [Right("q1"), Suggested("q2"), Outside("o1", DecisionKind.Fallback)]);

    [Fact]
    public void ZeroAnswersWithScoreDriftIsUnchanged() =>
        Verify("UNCHANGED", "", [Suggested("q1"), Missed("q2")],
            [Suggested("q1") with { Confidence = 0.81, Margin = 0.19 }, Missed("q2")]);

    [Fact]
    public void LosingAllSuggestionsHolds() =>
        Verify("HOLD", "IN_SCOPE_ALL_FALLBACK", [Suggested("q1"), Missed("q2")], [Missed("q1"), Missed("q2")]);

    [Fact]
    public void LostTopMatchNeedsReview()
    {
        Prediction[] before = [Right("q1"), Suggested("q2")];
        Verify("REVIEW", "TOP_MATCH_LOST", before, [Right("q1"), Suggested("q2") with { Top = "B" }]);
        Verify("REVIEW", "SUGGESTION_LOST,TOP_MATCH_LOST", before, [Right("q1"), Missed("q2") with { Top = null }]);
    }

    [Fact]
    public void OffsetDowngradeNeedsReviewAndIdsAreSorted()
    {
        var result = Verify("REVIEW", "CORRECT_ANSWER_DOWNGRADED",
            [Suggested("q2"), Right("q1")], [Right("q2"), Suggested("q1")]);
        Assert.Equal("q1,q2", Join(result.ChangedIds));
    }

    [Fact]
    public void NewOutOfScopeSuggestionNeedsReview()
    {
        var result = Verify("REVIEW", "NEW_OUT_OF_SCOPE_SUGGESTION", Healthy(),
            [Right("q1"), Right("q2"), Outside("o1", DecisionKind.Suggest)]);
        Assert.Empty(result.NewOutOfScopeIds);
        Assert.Equal("o1", Join(result.ChangedIds));
    }

    [Fact]
    public void ReorderedQuestionsAreUnchanged()
    {
        var items = Healthy();
        Assert.Empty(Verify("UNCHANGED", "", items, [items[2], items[1], items[0]]).ChangedIds);
    }

    [Fact]
    public void ImprovementIsNotRegression()
    {
        var result = Verify("NO_REGRESSION", "", [Right("q1"), Suggested("q2")], [Right("q1"), Right("q2")]);
        Assert.Equal("q2", Join(result.ChangedIds));
    }

    [Fact]
    public void InvalidOrMisalignedInputThrowsOnEitherSide()
    {
        var good = Right("q1");
        Prediction[] valid = [good];
        Prediction[][] invalid =
        [
            [],
            [good, good],
            [good, Right("q2")],
            [Right("q2")],
            [good with { Id = " " }],
            [good with { Locale = "en" }],
            [good with { Expected = "B" }],
            [good with { Expected = null }],
            [good with { Top = null }],
            [good with { Confidence = double.NaN }],
            [good with { Confidence = 1.1 }],
            [good with { Margin = double.PositiveInfinity }],
            [good with { Decision = (DecisionKind)99 }],
        ];
        foreach (var bad in invalid)
        {
            Assert.Throws<InvalidDataException>(() => ReleasePolicy.Compare(valid, bad));
            Assert.Throws<InvalidDataException>(() => ReleasePolicy.Compare(bad, valid));
        }
    }

    [Fact]
    public void ReplacingOneWrongDirectAnswerWithAnotherHolds()
    {
        var wrong = Wrong("q1");
        Verify("HOLD", "NEW_WRONG_ANSWER", [wrong], [wrong with { Top = "C" }]);
    }

    [Fact]
    public void LosingSomeSuggestionsNeedsReview() =>
        Verify("REVIEW", "SUGGESTION_LOST", [Suggested("q1"), Suggested("q2")], [Missed("q1"), Suggested("q2")]);

    private static Assessment Verify(string verdict, string reasons, Prediction[] before, Prediction[] after)
    {
        var result = ReleasePolicy.Compare(before, after);
        Assert.Equal(verdict, result.Verdict);
        Assert.Equal(reasons, Join(result.Reasons));
        return result;
    }

    private static string Join(string[] values) => string.Join(',', values);

    private static Prediction[] Healthy() => [Right("q1"), Right("q2"), Outside("o1", DecisionKind.Fallback)];

    private static Prediction Right(string id) => new(id, "zh-TW", "A", "A", DecisionKind.Answer, 0.8, 0.2);

    private static Prediction Wrong(string id) => Right(id) with { Top = "B" };

    private static Prediction Suggested(string id) => Right(id) with { Decision = DecisionKind.Suggest };

    private static Prediction Missed(string id) => Right(id) with { Decision = DecisionKind.Fallback };

    private static Prediction Outside(string id, DecisionKind decision) =>
        Right(id) with { Expected = null, Decision = decision };
}
