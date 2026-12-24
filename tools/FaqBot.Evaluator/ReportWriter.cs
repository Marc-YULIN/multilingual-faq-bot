using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using FaqBot.Core;

namespace FaqBot.Evaluator;

internal sealed record Ratio(int Numerator, int Denominator)
{
    public double? Rate => Denominator == 0 ? null : (double)Numerator / Denominator;
    public override string ToString() => Denominator == 0 ? "N/A (0/0)" : $"{Numerator}/{Denominator}";
}

internal sealed record Breakdown(string Locale, Ratio Top1, Ratio Coverage, Ratio Precision, Ratio WrongAnswers,
    Ratio Suggestions, Ratio Fallback, Ratio OutsideAnswers, Ratio OutsideFallback)
{
    internal static Breakdown From(string locale, Prediction[] rows)
    {
        var inside = rows.Where(x => x.Expected is not null).ToArray();
        var outside = rows.Where(x => x.Expected is null).ToArray();
        var answers = inside.Where(x => x.Decision == DecisionKind.Answer).ToArray();
        var correct = answers.Count(x => x.Expected == x.Top);
        return new(locale,
            new(inside.Count(x => x.Expected == x.Top), inside.Length),
            new(answers.Length, inside.Length), new(correct, answers.Length),
            new(answers.Length - correct, answers.Length),
            new(inside.Count(x => x.Decision == DecisionKind.Suggest), inside.Length),
            new(inside.Count(x => x.Decision == DecisionKind.Fallback), inside.Length),
            new(outside.Count(x => x.Decision == DecisionKind.Answer), outside.Length),
            new(outside.Count(x => x.Decision == DecisionKind.Fallback), outside.Length));
    }
}

internal static class ReportWriter
{
    internal static string Write(Comparison report)
    {
        var root = Path.Combine("artifacts", "faq-evaluation");
        var id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture);
        var folder = Path.Combine(root, id);
        var staging = folder + ".partial";
        using var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("report.html")
            ?? throw new InvalidDataException("Missing report template."));
        var template = reader.ReadToEnd();
        if (!template.Contains("@@RESULTS@@", StringComparison.Ordinal))
            throw new InvalidDataException("Missing report data slot.");

        // 不覆寫上一份報告。全部檔案成功寫完才讓本次結果出現在正式目錄。
        Directory.CreateDirectory(staging);
        var json = JsonSerializer.Serialize(report, ReleaseSuite.Json);
        File.WriteAllText(Path.Combine(staging, "results.json"), json);
        File.WriteAllText(Path.Combine(staging, "summary.md"), Summary(report));
        File.WriteAllText(Path.Combine(staging, "index.html"), template.Replace("@@RESULTS@@", json, StringComparison.Ordinal));
        Directory.Move(staging, folder);
        return folder;
    }

    private static string Summary(Comparison report)
    {
        var text = new StringBuilder("# FAQ release evaluation / 四語客服版本驗收\n\n");
        text.AppendLine(CultureInfo.InvariantCulture, $"**{report.Verdict}** · Candidate {report.Candidate:F2} · Base `{report.ReferenceCommit}`");
        text.AppendLine("\nSynthetic retrieval and routing only. No model calls. / 合成題僅驗證檢索與分流，未呼叫模型。");
        text.AppendLine("\n| Set | Answer threshold | Locale | Top-1 | Coverage | Precision | Wrong/direct | Suggest | Fallback | OOS direct | OOS fallback |");
        text.AppendLine("|---|---:|---|---:|---:|---:|---:|---:|---:|---:|---:|");
        foreach (var run in report.Experiments)
            foreach (var m in run.Breakdown)
                text.AppendLine(CultureInfo.InvariantCulture,
                    $"| {run.Suite} | {run.Threshold:F2} | {m.Locale} | {m.Top1} | {m.Coverage} | {m.Precision} | {m.WrongAnswers} | {m.Suggestions} | {m.Fallback} | {m.OutsideAnswers} | {m.OutsideFallback} |");
        text.AppendLine("\n## Changes against the frozen reference / 與固定版本的差異");
        foreach (var run in report.Experiments)
        {
            text.AppendLine(CultureInfo.InvariantCulture,
                $"\n### {run.Suite} · {run.Threshold:F2} · {run.Assessment.Verdict} ({run.Assessment.ChangedIds.Length})\n");
            if (run.Assessment.Reasons.Length > 0) text.AppendLine(string.Join(", ", run.Assessment.Reasons));
            foreach (var row in run.Details.Where(x => x.Changed))
                text.AppendLine(CultureInfo.InvariantCulture, $"- {row.Current.Id} · {row.Current.Locale} · {row.Reference.Top ?? "—"}/{row.Reference.Decision} → {row.Current.Top ?? "—"}/{row.Current.Decision} · {row.Reason}");
        }
        text.AppendLine("\n## Separate fault injections / 獨立反例\n");
        foreach (var control in report.Controls)
            text.AppendLine(CultureInfo.InvariantCulture, $"- {control.Fault} → {control.Injected} → {control.Restored}");
        return text.ToString();
    }
}
