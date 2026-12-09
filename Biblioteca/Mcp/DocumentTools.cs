// Mcp/DocumentTools.cs
// Tool-ul MCP pentru RAG: căutare după SENS în regulament și în descrierile cărților.
// Agentul din Î7 îl descoperă singur (tools/list), fără modificări de cod.
using System.ComponentModel;
using ModelContextProtocol.Server;

[McpServerToolType]
public class DocumentTools
{
    [McpServerTool(Name = "search_documents", ReadOnly = true, Destructive = false, OpenWorld = false)]
    [Description("Caută după sens în regulamentul Bibliotecii și în descrierile cărților. " +
                 "Folosește-l pentru întrebări despre reguli (împrumut, termene, penalități, program, sala de lectură) " +
                 "și când cititorul descrie subiectul unei cărți, nu titlul ei. " +
                 "Întoarce fragmentele cele mai apropiate de întrebare, cu sursa, titlul și scorul de similaritate (0–1).")]
    public static Task<List<DocumentHit>> SearchDocuments(
        DocumentIndex index,                                   // injecție de dependențe
        [Description("Întrebarea sau descrierea, în cuvintele cititorului.")] string query,
        [Description("Unde caută: 'regulament', 'carte' sau gol pentru ambele.")] string? source = null,
        [Description("Câte fragmente (1–8). Implicit 3.")] int top = 3,
        CancellationToken ct = default)
    {
        var src = string.IsNullOrWhiteSpace(source) ? null : source.Trim().ToLowerInvariant();
        return index.SearchAsync(query, Math.Clamp(top, 1, 8), src, ct);
    }
}
