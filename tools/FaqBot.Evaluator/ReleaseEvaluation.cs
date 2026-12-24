using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using FaqBot.Core;

namespace FaqBot.Evaluator;

internal sealed record Detail(string Question, Prediction Reference, Prediction Current, string Reason, bool Changed);
internal sealed record Experiment(string Suite, double Threshold, Assessment Assessment, Breakdown[] Breakdown, Detail[] Details);
internal sealed record Control(string Fault, string Injected, string Restored, string[] Reasons);
internal sealed record Comparison(string ReferenceCommit, string EngineSha256, double Candidate, double SuggestThreshold,
    double MinMargin, double K, string Verdict, Experiment[] Experiments, Control[] Controls);

internal static class ReleaseEvaluation
{
    private static readonly double[] Thresholds = [.62, .75, .50];
    private static readonly string[] Severity = ["HOLD", "REGRESSION", "REVIEW", "NO_REGRESSION", "UNCHANGED"];

    public static int Run(string[] args)
    {
        if (args.Length != 1 && (args.Length != 3 || args[1] != "--candidate" ||
            !double.TryParse(args[2], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ||
            !Thresholds.Contains(value)))
        {
            Console.Error.WriteLine("Usage: --compare [--candidate 0.62|0.75|0.50]");
            return 2;
        }

        try
        {
            var selected = args.Length == 1 ? Thresholds[0] : double.Parse(args[2], CultureInfo.InvariantCulture);
            var inputs = ReleaseSuite.Load();
            var options = ReleaseSuite.Settings();
            var experiments = new List<Experiment>();
            foreach (var threshold in Thresholds)
            {
                var settings = new RetrievalOptions { AnswerThreshold = threshold,
                    SuggestThreshold = options.SuggestThreshold, MinMargin = options.MinMargin, K = options.K };
                var engine = new FaqEngine(inputs.Items, inputs.Synonyms, settings);
                foreach (var suite in inputs.Suites)
                    experiments.Add(Measure(suite, engine, settings));
            }

            var outcomes = experiments.Where(x => x.Threshold == selected).Select(x => x.Assessment.Verdict).ToArray();
            var verdict = Severity.First(outcomes.Contains);
            using var assembly = File.OpenRead(typeof(FaqEngine).Assembly.Location);
            var comparison = new Comparison(ReleaseSuite.Revision, Convert.ToHexString(SHA256.HashData(assembly)),
                selected, options.SuggestThreshold, options.MinMargin, options.K, verdict, experiments.ToArray(),
                VerifyControls(inputs.Suites.Single(x => x.Name == "dev").Reference));
            var folder = ReportWriter.Write(comparison);
            foreach (var item in experiments)
                Console.WriteLine(FormattableString.Invariant(
                    $"{item.Suite,-10} {item.Threshold:F2} {item.Assessment.Verdict,-15} changed={item.Assessment.ChangedIds.Length}"));
            Console.WriteLine(FormattableString.Invariant($"Candidate {selected:F2}: {verdict} | {folder}"));
            return verdict switch { "HOLD" or "REGRESSION" => 1, "REVIEW" => 3, _ => 0 };
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or JsonException or ArgumentException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"INVALID: no verdict. {ex.Message}");
            return 2;
        }
    }

    // 只在凍結的基準副本注入故障，避免把測試資料當成真實候選結果。
    private static Control[] VerifyControls(Prediction[] baseline)
    {
        var allFallback = baseline.Select(p => p with { Decision = DecisionKind.Fallback }).ToArray();
        var outside = baseline.First(p => p.Expected is null);
        var example = baseline.First(p => p.Expected is not null).Expected;
        var unsafeAnswer = baseline.Select(p => p.Id == outside.Id
            ? p with { Decision = DecisionKind.Answer, Top = example } : p).ToArray();
        return [Check("IN_SCOPE_ALL_FALLBACK", allFallback), Check("NEW_OUT_OF_SCOPE_ANSWER", unsafeAnswer)];

        Control Check(string fault, Prediction[] injected)
        {
            var broken = ReleasePolicy.Compare(baseline, injected);
            var restored = ReleasePolicy.Compare(baseline, baseline);
            if (broken.Verdict != "HOLD" || !broken.Reasons.Contains(fault) || restored.Verdict != "UNCHANGED")
                throw new InvalidDataException($"Control failed: {fault}.");
            return new(fault, broken.Verdict, restored.Verdict, broken.Reasons);
        }
    }

    private static Experiment Measure(Suite suite, FaqEngine engine, RetrievalOptions options)
    {
        var rows = suite.Questions.Select(q =>
        {
            var item = q.Case;
            var result = engine.Search(item.Question, item.Locale);
            return new Prediction(q.Id, result.Language.Locale, item.ExpectedFaqId, result.Hits.FirstOrDefault()?.FaqId,
                result.Decision, result.Confidence, result.Margin);
        }).ToArray();
        var assessment = ReleasePolicy.Compare(suite.Reference, rows);
        var baseline = suite.Reference.ToDictionary(x => x.Id, StringComparer.Ordinal);
        var details = rows.Select((r, i) => new Detail(suite.Questions[i].Case.Question, baseline[r.Id], r,
            Reason(r, options), assessment.ChangedIds.Contains(r.Id))).ToArray();
        var metrics = SupportedLocales.All.Prepend("ALL").Select(locale =>
            Breakdown.From(locale, rows.Where(x => locale == "ALL" || x.Locale == locale).ToArray())).ToArray();
        return new(suite.Name, options.AnswerThreshold, assessment, metrics, details);
    }

    private static string Reason(Prediction p, RetrievalOptions options) => p.Decision switch
    {
        DecisionKind.Answer => "ANSWER_THRESHOLDS_MET",
        DecisionKind.Suggest when p.Confidence < options.AnswerThreshold && p.Margin < options.MinMargin => "LOW_SCORE_AND_MARGIN",
        DecisionKind.Suggest when p.Margin < options.MinMargin => "NARROW_MARGIN",
        DecisionKind.Suggest => "BELOW_ANSWER_THRESHOLD",
        _ when p.Top is null => "NO_MATCH",
        _ => "BELOW_SUGGEST_THRESHOLD"
    };
}
