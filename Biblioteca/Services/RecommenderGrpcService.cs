// Services/RecommenderGrpcService.cs
// Implementarea serviciului din recommender.proto.
// Recommender.RecommenderBase este generata la build din fisierul .proto (folderul obj).
using BibliotecaGrpc;
using Grpc.Core;
using Biblioteca.Data;
using Biblioteca.Models;

namespace Biblioteca.Services;

public class RecommenderGrpcService(
    RecommendationService recs,
    LibraryContext db,
    ILogger<RecommenderGrpcService> logger) : Recommender.RecommenderBase
{
    public override async Task<RecommendReply> Recommend(
        RecommendRequest request, ServerCallContext context)
    {
        if (request.ReaderId <= 0)
            throw new RpcException(new Status(StatusCode.InvalidArgument,
                "reader_id trebuie să fie un număr pozitiv."));
        if (request.Top > 20)
            throw new RpcException(new Status(StatusCode.InvalidArgument,
                "top poate fi cel mult 20."));

        var list = await recs.RecommendAsync(
            request.ReaderId, request.Top, context.CancellationToken);

        var reply = new RecommendReply();
        reply.Books.AddRange(list.Select(ToMessage));
        return reply;
    }

    public override async Task StreamRecommendations(
        RecommendRequest request,
        IServerStreamWriter<BookScore> responseStream,
        ServerCallContext context)
    {
        if (request.ReaderId <= 0)
            throw new RpcException(new Status(StatusCode.InvalidArgument,
                "reader_id trebuie să fie un număr pozitiv."));
        if (request.Top > 20)
            throw new RpcException(new Status(StatusCode.InvalidArgument,
                "top poate fi cel mult 20."));

        var list = await recs.RecommendAsync(
            request.ReaderId, request.Top, context.CancellationToken);

        foreach (var r in list)
        {
            await responseStream.WriteAsync(ToMessage(r));
            await Task.Delay(500, context.CancellationToken);
        }
    }

    public override async Task<RateSummary> RateBooks(
        IAsyncStreamReader<RatingInput> requestStream, ServerCallContext context)
    {
        int saved = 0, rejected = 0;
        double sum = 0;

        await foreach (var r in requestStream.ReadAllAsync(context.CancellationToken))
        {
            if (r.Stars is < 1 or > 5) { rejected++; continue; }

            db.Rating.Add(new Rating
            {
                ReaderId = r.ReaderId,
                BookID = r.BookId,
                Stars = r.Stars,
                CreatedAt = DateTime.UtcNow
            });
            saved++;
            sum += r.Stars;
        }

        await db.SaveChangesAsync(context.CancellationToken);
        logger.LogInformation("RateBooks: {Saved} salvate, {Rejected} respinse", saved, rejected);

        return new RateSummary
        {
            Saved = saved,
            Rejected = rejected,
            Average = saved == 0 ? 0 : sum / saved
        };
    }

    private static BookScore ToMessage(RecommendationResult r) => new()
    {
        BookId = r.BookId,
        Title = r.Title,
        Score = r.Score,
        Fallback = r.Fallback,
        Label = r.Fallback ? "Populară (cititor nou)"
              : r.Score >= 4.0f ? "Foarte recomandată"
              : r.Score >= 3.0f ? "Recomandată" : "Neutră"
    };
}