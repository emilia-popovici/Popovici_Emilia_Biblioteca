using System.Text.Json;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using OpenAI;
using System.ClientModel;

const string McpEndpoint = "http://localhost:5049/mcp";
const string OllamaEndpoint = "http://localhost:11434/v1";
const string Model = "llama3.2";

var transport = new HttpClientTransport(new HttpClientTransportOptions
{
    Endpoint = new Uri(McpEndpoint)
});
await using McpClient mcp = await McpClient.CreateAsync(transport);
IList<McpClientTool> tools = await mcp.ListToolsAsync();

Console.Write("1 Inspector; 2 Agent; 3 Căutare documente; 4 Evaluare; 5 Evaluare prag > ");
switch (Console.ReadLine())
{
    case "1": await Inspector(); break;
    case "3": await CautareDocumente(); break;
    case "4": await Evaluare(); break;
    case "5": await EvaluarePrag(); break;
    default: await Agent(); break;
}

async Task CautareDocumente()
{
    while (true)
    {
        Console.Write("\nÎntrebare (Enter = ieșire): ");
        var query = Console.ReadLine();
        if (string.IsNullOrWhiteSpace(query)) break;
        Console.Write("Sursa (regulament / carte / Enter = ambele): ");
        var source = Console.ReadLine();
        Console.Write("Câte fragmente (1–8, Enter = 3): ");
        int top = int.TryParse(Console.ReadLine(), out var k) ? k : 3;

        CallToolResult result = await mcp.CallToolAsync("search_documents",
            new Dictionary<string, object?> { ["query"] = query, ["source"] = source, ["top"] = top });

        if (result.IsError == true)
        {
            foreach (var b in result.Content.OfType<TextContentBlock>()) Console.WriteLine($"Eroare: {b.Text}");
            continue;
        }
        foreach (var block in result.Content.OfType<TextContentBlock>())
        {
            using var doc = JsonDocument.Parse(block.Text);
            int i = 1;
            foreach (var hit in doc.RootElement.EnumerateArray())
            {
                Console.WriteLine($"\n{i++}. [{Camp(hit, "score").GetDouble():F3}] " +
                                  $"{Camp(hit, "source")} · {Camp(hit, "title")}");
                Console.WriteLine($"   {Camp(hit, "text")}");
            }
        }
    }
}

static JsonElement Camp(JsonElement e, string name) =>
    e.EnumerateObject().First(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).Value;

async Task Evaluare()
{
    Console.Write("Numele configurației (de ex. C1-sectiuni): ");
    var config = (Console.ReadLine() ?? "").Trim();
    if (config.Length == 0) config = "fara-nume";
    foreach (var c in Path.GetInvalidFileNameChars()) config = config.Replace(c, '-');

    var items = JsonSerializer.Deserialize<List<EvalItem>>(
        File.ReadAllText("eval.json"),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];

    var rows = new List<EvalRow>();
    foreach (var it in items)
    {
        CallToolResult r = await mcp.CallToolAsync("search_documents",
            new Dictionary<string, object?> { ["query"] = it.Question, ["source"] = it.Source, ["top"] = 5 });
        int place = 0; double firstScore = 0; int i = 0;
        foreach (var block in r.Content.OfType<TextContentBlock>())
        {
            using var doc = JsonDocument.Parse(block.Text);
            foreach (var hit in doc.RootElement.EnumerateArray())
            {
                i++;
                if (i == 1) firstScore = Camp(hit, "score").GetDouble();
                var title = Camp(hit, "title").GetString() ?? "";
                if (place == 0 && title.StartsWith(it.Expected, StringComparison.OrdinalIgnoreCase)) place = i;
            }
        }
        rows.Add(new EvalRow(it.Question, it.Expected, place, Math.Round(firstScore, 3)));
        Console.WriteLine($"{(place == 0 ? "negăsit" : "locul " + place),-9} [{firstScore:F3}] {it.Question}");
    }

    double Recall(int k) => rows.Count == 0 ? 0 : Math.Round(rows.Count(x => x.Place > 0 && x.Place <= k) / (double)rows.Count, 3);
    var summary = new
    {
        configuration = config,
        timestampUtc = DateTime.UtcNow.ToString("o"),
        machine = Environment.MachineName,
        commit = GitCommit(),
        questions = rows.Count,
        recallAt1 = Recall(1), recallAt3 = Recall(3), recallAt5 = Recall(5),
        rows
    };
    Console.WriteLine($"\nrecall@1 = {summary.recallAt1} · recall@3 = {summary.recallAt3} · recall@5 = {summary.recallAt5}");

    Directory.CreateDirectory("results");
    var path = Path.Combine("results", $"{config}.json");
    File.WriteAllText(path, JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine($"Rezultatele au fost scrise în {Path.GetFullPath(path)}.");
}

// evaluarea pragului de scor pe toate cele 40 de intrebari din eval_regulament.json
async Task EvaluarePrag()
{
    var items = JsonSerializer.Deserialize<List<EvalItem>>(
        File.ReadAllText("eval_regulament.json"),
        new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];

    var rawResults = new List<(EvalItem Item, string TopTitle, double TopScore, bool HasAnswer)>();

    Console.WriteLine($"\nSe interogheaza {items.Count} intrebari din eval_regulament.json...\n");
    foreach (var it in items)
    {
        CallToolResult r = await mcp.CallToolAsync("search_documents",
            new Dictionary<string, object?> { ["query"] = it.Question, ["source"] = it.Source ?? "regulament", ["top"] = 1 });

        double topScore = 0;
        string topTitle = "";
        foreach (var block in r.Content.OfType<TextContentBlock>())
        {
            using var doc = JsonDocument.Parse(block.Text);
            foreach (var hit in doc.RootElement.EnumerateArray())
            {
                topScore = Camp(hit, "score").GetDouble();
                topTitle = Camp(hit, "title").GetString() ?? "";
                break;
            }
        }

        bool hasAnswer = !string.Equals(it.Expected.Trim(), "(fără răspuns)", StringComparison.OrdinalIgnoreCase);
        rawResults.Add((it, topTitle, Math.Round(topScore, 3), hasAnswer));
        Console.WriteLine($"[{topScore:F3}] {(hasAnswer ? "CU RASPUNS  " : "FARA RASPUNS")} | {it.Question}");
    }

    var configs = new (string Name, double Threshold)[]
    {
        ("C1-prag-0.70", 0.70),
        ("C2-prag-0.65", 0.65),
        ("C3-prag-0.75", 0.75)
    };

    Directory.CreateDirectory("results");
    Console.WriteLine("\nREZULTATE COMPARATIVE (40 intrebari: 30 cu raspuns, 10 fara raspuns) ===");
    foreach (var (name, threshold) in configs)
    {
        int tp = 0, fp = 0, fn = 0, tn = 0;
        var rows = new List<object>();

        foreach (var (it, topTitle, topScore, hasAnswer) in rawResults)
        {
            bool predictedAnswered = topScore >= threshold;
            bool correctSection = hasAnswer && topTitle.StartsWith(it.Expected, StringComparison.OrdinalIgnoreCase);

            if (predictedAnswered && hasAnswer) tp++;
            else if (predictedAnswered && !hasAnswer) fp++;
            else if (!predictedAnswered && hasAnswer) fn++;
            else tn++;

            rows.Add(new
            {
                question = it.Question,
                expected = it.Expected,
                hasAnswer,
                topTitle,
                topScore,
                predictedAnswered,
                correctSection
            });
        }

        double precision = (tp + fp) == 0 ? 0 : Math.Round(tp / (double)(tp + fp), 4);
        double recall = (tp + fn) == 0 ? 0 : Math.Round(tp / (double)(tp + fn), 4);
        double f1 = (precision + recall) == 0 ? 0 : Math.Round(2 * precision * recall / (precision + recall), 4);

        Console.WriteLine($"{name,-14} | prag={threshold:F2} | TP={tp,2} FP={fp,2} FN={fn,2} TN={tn,2} | Precizie={precision:F4} | Recall={recall:F4} | F1={f1:F4}");

        var summary = new
        {
            configuration = name,
            threshold,
            timestampUtc = DateTime.UtcNow.ToString("o"),
            machine = Environment.MachineName,
            commit = GitCommit(),
            totalQuestions = rawResults.Count,
            tp, fp, fn, tn,
            precision,
            recall,
            f1,
            rows
        };

        var path = Path.Combine("results", $"{name}.json");
        File.WriteAllText(path, JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
    }
}

static string GitCommit()
{
    try
    {
        var psi = new System.Diagnostics.ProcessStartInfo("git", "rev-parse --short HEAD")
        { RedirectStandardOutput = true, UseShellExecute = false };
        using var p = System.Diagnostics.Process.Start(psi)!;
        var s = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit();
        return s.Length > 0 ? s : "necunoscut";
    }
    catch { return "necunoscut"; }
}

async Task Inspector()
{
    foreach (var t in tools)
    {
        Console.WriteLine($"\n== {t.Name}\n{t.Description}");
        Console.WriteLine(JsonSerializer.Serialize(t.JsonSchema,
            new JsonSerializerOptions { WriteIndented = true }));
    }

    Console.Write("\nCăutați în catalog (search_books): ");
    var query = Console.ReadLine() ?? "";
    CallToolResult result = await mcp.CallToolAsync("search_books",
        new Dictionary<string, object?> { ["query"] = query });

    Console.WriteLine($"IsError: {result.IsError}");
    foreach (var block in result.Content.OfType<TextContentBlock>())
        Console.WriteLine(block.Text);
}

async Task Agent()
{
    IChatClient chat = new ChatClientBuilder(
            new OpenAIClient(new ApiKeyCredential("ollama"),
                             new OpenAIClientOptions { Endpoint = new Uri(OllamaEndpoint) })
                .GetChatClient(Model)
                .AsIChatClient())
        .UseFunctionInvocation()
        .Build();

    List<ChatMessage> messages =
    [
        new(ChatRole.System,
            "Ești asistentul Bibliotecii FSEGA. Răspunzi în limba română. " +
            "Pentru orice informație despre cărți, cititori sau recomandări folosește tool-urile. " +
            "Nu inventa titluri, prețuri sau autori: dacă tool-urile nu întorc informația, spune că nu o ai. " +
            "Pentru reguli ale bibliotecii (împrumut, termene, penalități, program) folosește search_documents " +
            "și răspunde doar din fragmentele găsite, menționând secțiunea din regulament. " +
            "Dacă fragmentele nu conțin răspunsul, spune că regulamentul nu precizează.")
    ];
    var options = new ChatOptions { Tools = [.. tools] };

    Console.WriteLine($"Tool-uri disponibile: {string.Join(", ", tools.Select(t => t.Name))}");
    while (true)
    {
        Console.Write("\nTu: ");
        var question = Console.ReadLine();
        if (string.IsNullOrWhiteSpace(question)) break;

        messages.Add(new(ChatRole.User, question));
        ChatResponse response = await chat.GetResponseAsync(messages, options);
        messages.AddMessages(response);

        foreach (var call in response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>())
        {
            var args = string.Join(", ", (call.Arguments ?? new Dictionary<string, object?>())
                .Select(a => $"{a.Key}={a.Value}"));
            Console.WriteLine($"  [tool] {call.Name}({args})");
        }
        Console.WriteLine($"Asistent: {response.Text}");
    }
}

record EvalItem(string Question, string? Source, string Expected);
record EvalRow(string Question, string Expected, int Place, double FirstScore);
