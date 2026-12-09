// Rag/DocumentChunk.cs
// Un fragment (chunk) din colecția vectorială a Bibliotecii:
// o secțiune din regulament sau descrierea unei cărți.
using Microsoft.Extensions.VectorData;

public class DocumentChunk
{
    [VectorStoreKey]
    public string Id { get; set; } = "";                 // de ex. "regulament-06" sau "carte-4"

    [VectorStoreData(IsIndexed = true)]
    public string Source { get; set; } = "";             // "regulament" sau "carte" (se poate filtra)

    [VectorStoreData]
    public string Title { get; set; } = "";              // titlul secțiunii sau al cărții

    [VectorStoreData]
    public string Text { get; set; } = "";               // textul fragmentului (îl păstrăm pentru răspuns)

    // Textul din care se calculează embedding-ul. Fiind de tip string, vectorul este generat
    // AUTOMAT de IEmbeddingGenerator-ul configurat pe colecție, la upsert și la căutare.
    // 768 = dimensiunea vectorilor produși de embeddinggemma și de nomic-embed-text.
    [VectorStoreVector(768, DistanceFunction = DistanceFunction.CosineSimilarity)]
    public string Embedding { get; set; } = "";
}

// Ce întoarce tool-ul MCP: fragmentul, sursa și scorul de similaritate (mai mare = mai apropiat).
public record DocumentHit(string Source, string Title, string Text, double Score);
