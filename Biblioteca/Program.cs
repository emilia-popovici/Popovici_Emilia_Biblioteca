using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Biblioteca.Data;
using Biblioteca.Api;
using Scalar.AspNetCore;
using Microsoft.Extensions.AI;
using OllamaSharp;
using Microsoft.Extensions.ML;
using Biblioteca.Models;
using Biblioteca.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<LibraryContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("LibraryContext") ?? throw new InvalidOperationException("Connection string 'LibraryContext' not found.")));

// Add services to the container.
builder.Services.AddControllersWithViews();
builder.Services.AddValidation();
builder.Services.AddOpenApi();

IChatClient chat = new OllamaApiClient(new Uri("http://localhost:11434"), "llama3.2");
builder.Services.AddChatClient(chat);

builder.Services
    .AddPredictionEnginePool<BookRating, BookRatingPrediction>()
    .FromFile(modelName: "BookRecommender",
              filePath: "MLModels/BookRecommender.zip",
              watchForChanges: true);

builder.Services.AddScoped<RecommenderTrainer>();

builder.Services.AddPredictionEnginePool<BookText, GenrePrediction>()
    .FromFile(modelName: "GenreClassifier",
              filePath: "MLModels/GenreClassifier.zip", watchForChanges: true);


builder.Services.AddGrpc();
builder.Services.AddScoped<RecommendationService>();

builder.Services.AddMcpServer()
    .WithHttpTransport()
    .WithToolsFromAssembly();

builder.Services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(
    new OllamaApiClient(new Uri("http://localhost:11434"), "nomic-embed-text"));
builder.Services.AddSingleton<DocumentIndex>();

builder.Services.AddKeyedSingleton<IChatClient>("ollama",
    new OllamaApiClient(new Uri("http://localhost:11434"), "llama3.2"));

var app = builder.Build();
app.MapLibraryApi();

app.MapMcp("/mcp");

app.MapGrpcService<RecommenderGrpcService>();

app.MapPost("/api/v2/books/{id:int}/pitch", async (int id, LibraryContext db, IChatClient ai) =>
{
    var b = await db.Book.Include(x => x.Author).Include(x => x.Genre)
                         .FirstOrDefaultAsync(x => x.ID == id);
    if (b is null) return Results.NotFound();

    List<ChatMessage> messages =
    [
        new(ChatRole.System, "Ești bibliotecar. Răspunde în română, în cel mult 2 propoziții."),
        new(ChatRole.User, $"Recomandă „{b.Title}” de {b.Author?.FullName} " +
                           $"({b.Genre?.Name}). Descriere: {b.Description}")
    ];
    ChatResponse r = await ai.GetResponseAsync(messages);
    return Results.Ok(new { b.Title, Pitch = r.Text });
});

app.MapGet("/api/v2/ask", async (string q, IChatClient ai) =>
    (await ai.GetResponseAsync(q)).Text);

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<LibraryContext>();
    db.Database.Migrate();
    LibrarySeed.Seed(db);
    var index = scope.ServiceProvider.GetRequiredService<DocumentIndex>();
    await index.BuildAsync(db, Path.Combine(app.Environment.ContentRootPath, "Docs", "regulament.md"));
}

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
else
{
    
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapControllerRoute(
    name: "start",
    pattern: "start",
    defaults: new { controller = "Home", action = "Index" });

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

app.UseHttpsRedirection();
app.UseRouting();

app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapGet("/api/v2/readers/{id:int}/recommendations",
    async (int id, int? top, LibraryContext db,
           PredictionEnginePool<BookRating, BookRatingPrediction> pool) =>
{
    var n = Math.Clamp(top ?? 5, 1, 20);

    var rated = await db.Rating.Where(r => r.ReaderId == id)
                               .Select(r => r.BookID).ToListAsync();
    var candidates = await db.Book.AsNoTracking()
        .Where(b => !rated.Contains(b.ID))
        .Select(b => new { b.ID, b.Title }).ToListAsync();

    var recs = candidates
        .Select(b => new RecommendationDto(b.ID, b.Title,
            pool.Predict("BookRecommender",
                new BookRating { UserId = id, BookId = b.ID }).Score, false))
        .Where(r => !float.IsNaN(r.Score))
        .OrderByDescending(r => r.Score)
        .Take(n).ToList();

    //R1
    //if (recs.Count == 0)
    //{
        //recs = await db.Book.AsNoTracking()
            //.Select(b => new
            //{
                //b.ID,
                //b.Title,
                //Count = db.Rating.Count(r => r.BookID == b.ID),
                //Avg = db.Rating.Where(r => r.BookID == b.ID).Average(r => (double?)r.Stars) ?? 0
            //})
            //.OrderByDescending(x => x.Count)
            //.Take(n)
            //.Select(x => new RecommendationDto(x.ID, x.Title, (float)x.Avg, true))
            //.ToListAsync();
    //}

    //R2
    //if (recs.Count == 0)
    //{
        //recs = await db.Book.AsNoTracking()
            //.Where(b => db.Rating.Any(r => r.BookID == b.ID))
            //.Select(b => new
            //{
                //b.ID,
                //b.Title,
                //Avg = db.Rating.Where(r => r.BookID == b.ID).Average(r => r.Stars)
            //})
            //.OrderByDescending(x => x.Avg)
            //.Take(n)
            //.Select(x => new RecommendationDto(x.ID, x.Title, (float)x.Avg, true))
            //.ToListAsync();
    //}

    //R3
    if (recs.Count == 0)
    {
        const int minRatings = 10;
        recs = await db.Book.AsNoTracking()
            .Where(b => db.Rating.Count(r => r.BookID == b.ID) >= minRatings)
            .Select(b => new
            {
                b.ID,
                b.Title,
                Avg = db.Rating.Where(r => r.BookID == b.ID).Average(r => r.Stars)
            })
            .OrderByDescending(x => x.Avg)
            .Take(n)
            .Select(x => new RecommendationDto(x.ID, x.Title, (float)x.Avg, true))
            .ToListAsync();
    }

    return TypedResults.Ok(recs);
})
.WithTags("Recomandări");

app.Run();
