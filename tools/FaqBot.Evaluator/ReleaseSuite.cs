using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FaqBot.Core;

namespace FaqBot.Evaluator;

internal sealed record Question(string Id, EvaluationCase Case);
internal sealed record Suite(string Name, Question[] Questions, Prediction[] Reference);
internal sealed record ReleaseInputs(FaqItem[] Items, Dictionary<string, string[][]> Synonyms, Suite[] Suites);

internal static class ReleaseSuite
{
    public const string Revision = "acbfe2a7f126bd989789c9e751f7797b90218a6f";
    private const string Fixtures = "tools/FaqBot.Evaluator/fixtures/";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter<DecisionKind>(allowIntegerValues: false) }
    };

    // 題號以固定行序編排。先核對包含正解的完整檔案，再按題號連接，避免改題後沿用舊基準。
    private static string ReadLocked(string path, string expected)
    {
        var text = File.ReadAllText(path).ReplaceLineEndings("\n");
        var actual = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        if (actual != expected)
            throw new InvalidDataException($"Baseline input changed: {path}. Review the fixtures before comparing.");
        return text;
    }

    private static T[] Lines<T>(string text) where T : class =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<T>(line, Json) ?? throw new InvalidDataException("Null fixture row."))
            .ToArray();

    internal static ReleaseInputs Load()
    {
        var seed = ReadLocked("data/faq.seed.json", "4A13D9236091B7DB8A655063E3D9C209111A4B2B68FD62A091B1F342F73F135A");
        var synonyms = ReadLocked("data/synonyms.json", "ADE36B135D8FD5FD1CF2D6AE20C1E79DF6FF62659CA4BF2383E987C4FC5DEEFB");
        var dev = ReadLocked("data/eval.jsonl", "D4B873757A27DE1882546575AB25B3389F026F783E0BE0447AE712A340C8E083");
        var challenge = ReadLocked(Fixtures + "challenge.jsonl", "5EE1E919E30EA8084475051B42112F814F731F9FBD3AAFFF79B1CEF2B406C238");
        var frozen = ReadLocked(Fixtures + "baseline.jsonl", "6CE665F8FFA1152E0ADF1B6697328AC0F799F7CDDBDE5C4897A62879DA15640F");
        var reference = Lines<Prediction>(frozen);
        if (reference.Length != 120) throw new InvalidDataException("Incomplete reference predictions.");
        return new(
            JsonSerializer.Deserialize<FaqItem[]>(seed, Json) ?? throw new InvalidDataException("Missing FAQs."),
            JsonSerializer.Deserialize<Dictionary<string, string[][]>>(synonyms, Json) ?? throw new InvalidDataException("Missing synonyms."),
            [Build("dev", dev, 20, reference), Build("challenge", challenge, 6, reference)]);
    }

    private static Suite Build(string name, string text, int expectedInScope, Prediction[] reference)
    {
        var questions = Lines<EvaluationCase>(text).Select((q, i) => new Question($"{name}-{i + 1:D3}", q)).ToArray();
        foreach (var locale in SupportedLocales.All)
        {
            var cases = questions.Where(q => q.Case.Locale == locale).ToArray();
            if (cases.Length != expectedInScope + 2 || cases.Count(q => q.Case.ExpectedFaqId is null) != 2)
                throw new InvalidDataException($"Incomplete locale: {name}/{locale}.");
        }
        return new(name, questions, reference.Where(x => x.Id.StartsWith(name + "-", StringComparison.Ordinal)).ToArray());
    }

    internal static RetrievalOptions Settings()
    {
        using var settings = JsonDocument.Parse(File.ReadAllText("src/FaqBot.Api/appsettings.json"));
        if (settings.RootElement.ValueKind != JsonValueKind.Object ||
            !settings.RootElement.TryGetProperty("Retrieval", out var raw) || raw.ValueKind != JsonValueKind.Object ||
            !raw.TryGetProperty("AnswerThreshold", out _) || !raw.TryGetProperty("SuggestThreshold", out _) ||
            !raw.TryGetProperty("MinMargin", out _) || !raw.TryGetProperty("K", out _))
            throw new InvalidDataException("Missing Retrieval configuration.");
        var configured = raw.Deserialize<RetrievalOptions>(Json) ?? throw new InvalidDataException("Invalid Retrieval configuration.");
        foreach (var options in new[] { configured, new RetrievalOptions() })
        {
            if (options is not { AnswerThreshold: .62, SuggestThreshold: .35, MinMargin: .08, K: 4 })
                throw new InvalidDataException("Retrieval settings differ from the reviewed reference.");
        }
        return configured;
    }
}
