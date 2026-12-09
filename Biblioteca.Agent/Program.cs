// Biblioteca.Agent (actualizat pentru Î8 și proiect)
// 1 = inspector (fara model de limbaj): ce vede clientul MCP
// 2 = agentul: Ollama + tool-urile MCP ale Bibliotecii
// 3 = căutare în documente (search_documents), fără model: fragmentele și scorurile
// 4 = NOU: evaluare pe eval.json (recall@1/3/5); scrie automat results/<configuratie>.json
using System.Text.Json;
using Microsoft.Extensions.AI;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using OpenAI;
using System.ClientModel;

// Portul https al aplicatiei Biblioteca (launchSettings.json)
const string McpEndpoint = "http://localhost:5049/mcp";
const string OllamaEndpoint = "http://localhost:11434/v1";
const string Model = "llama3.2";

var transport = new HttpClientTransport(new HttpClientTransportOptions
{
    Endpoint = new Uri(McpEndpoint)
});
await using McpClient mcp = await McpClient.CreateAsync(transport);
IList<McpClientTool> tools = await mcp.ListToolsAsync();

Console.Write("1 Inspector; 2 Agent; 3 Căutare în documente; 4 Evaluare > ");
switch (Console.ReadLine())
{
    case "1": await Inspector(); break;
    case "3": await CautareDocumente(); break;
    case "4": await Evaluare(); break;
    default: await Agent(); break;
}

// I8 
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

// campul unui obiect JSON, indiferent de litere mari/mici (Score sau score)
static JsonElement Camp(JsonElement e, string name) =>
    e.EnumerateObject().First(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)).Value;

// Î8 · instrumentul comun de evaluare (folosit în proiect)
// eval.json (lângă Program.cs, Copy to Output Directory = Copy if newer):
// [ { "question": "...", "source": "regulament", "expected": "6. Întârzieri și penalități" }, ... ]
// expected = începutul titlului fragmentului așteptat, ca în rezultatele search_documents.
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
    Console.WriteLine($"Rezultatele au fost scrise în {Path.GetFullPath(path)}. Copiați fișierul în repository și comiteți-l.");
}

// hash-ul commit-ului curent (sau "necunoscut", dacă git nu este disponibil)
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


// M1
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

// M2
async Task Agent()
{
    IChatClient chat = new ChatClientBuilder(
            new OpenAIClient(new ApiKeyCredential("ollama"),
                             new OpenAIClientOptions { Endpoint = new Uri(OllamaEndpoint) })
                .GetChatClient(Model)
                .AsIChatClient())
        .UseFunctionInvocation()        // execută automat tool-urile cerute de model
        .Build();

    List<ChatMessage> messages =
    [
        new(ChatRole.System,
            "Ești asistentul Bibliotecii FSEGA. Răspunzi în limba română. " +
            "Pentru orice informație despre cărți, cititori sau recomandări folosește tool-urile. " +
            "Nu inventa titluri, prețuri sau autori: dacă tool-urile nu întorc informația, spune că nu o ai. " +
            // I8: regulile vin din regulament, prin search_documents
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

        // urma agentului: ce tool-uri a apelat si cu ce argumente
        foreach (var call in response.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>())
        {
            var args = string.Join(", ", (call.Arguments ?? new Dictionary<string, object?>())
                .Select(a => $"{a.Key}={a.Value}"));
            Console.WriteLine($"  [tool] {call.Name}({args})");
        }
        Console.WriteLine($"Asistent: {response.Text}");
    }
}

// tipurile folosite de opțiunea 4 (declarațiile de tip stau după instrucțiunile de nivel superior)
record EvalItem(string Question, string? Source, string Expected);
record EvalRow(string Question, string Expected, int Place, double FirstScore);
