using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc;

namespace Erp.DigitalPrinterSimulator;

/// <summary>
/// La imprenta como servicio web: la parte que usa el ERP, con clave, y una página para ver lo que llegó y cambiar cómo se porta. Solo para el
/// equipo de quien desarrolla: la página no pide clave.
/// <para>Opciones: <c>--urls</c>, <c>--Simulator:Key</c> y <c>--Simulator:File</c> (vacío = no recuerda nada al cerrar).</para>
/// </summary>
public static class PrinterSimulatorApp
{
    public const string DefaultUrl = "http://127.0.0.1:5190";

    /// <summary>Inventada: no abre nada real.</summary>
    public const string DefaultKey = "imprenta-de-prueba";

    public static Task Main(string[] args) => Build(args).RunAsync();

    public static WebApplication Build(string[] args)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ApplicationName = typeof(PrinterSimulatorApp).Assembly.FullName });
        if (string.IsNullOrEmpty(builder.Configuration["urls"]))
        {
            builder.WebHost.UseUrls(DefaultUrl);
        }

        var file = builder.Configuration["Simulator:File"] ?? Path.Combine(AppContext.BaseDirectory, "imprenta-simulada.json");
        builder.Services.AddAntiforgery();
        builder.Services.AddSingleton(new PrinterBook(TimeProvider.System, file.Length == 0 ? null : file));

        var app = builder.Build();
        app.UseAntiforgery();
        MapApi(app, builder.Configuration["Simulator:Key"] ?? DefaultKey);
        MapPage(app);
        return app;
    }

    private static void MapApi(WebApplication app, string key)
    {
        var api = app.MapGroup("/api").AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            if (!Matches(http.Request.Headers.Authorization.ToString(), "Bearer " + key))
            {
                return Refuse(StatusCodes.Status401Unauthorized, "La clave no es válida.");
            }

            return http.RequestServices.GetRequiredService<PrinterBook>().Mode == PrinterMode.Outage
                ? Refuse(StatusCodes.Status503ServiceUnavailable, "La imprenta no está disponible.")
                : await next(context);
        });

        api.MapGet("/status", () => Results.Ok());
        api.MapGet("/documents/{id:guid}", (Guid id, PrinterBook book) => book.Find(id) is { } found ? Results.Ok(Answer(found)) : Results.NotFound());
        api.MapPut("/documents/{id:guid}", (Guid id, IncomingDocument document, PrinterBook book, HttpContext http) =>
        {
            var reply = book.Receive(id, document);
            if (book.Mode == PrinterMode.LostResponse)
            {
                http.Abort();
            }

            return reply.Verdict switch
            {
                Verdict.OutOfOrder => Refuse(StatusCodes.Status409Conflict, reply.Messages),
                Verdict.Rejected => Refuse(StatusCodes.Status422UnprocessableEntity, reply.Messages),
                _ => Results.Ok(Answer(reply.Document!)),
            };
        });
    }

    private static IResult Refuse(int status, params string[] messages) => Results.Json(new { messages }, statusCode: status);

    private static object Answer(PrintedDocument document) => new
    {
        document.Id,
        document.ControlNumber,
        document.AssignedAt,
        rangeFrom = PrinterBook.Format(1),
        rangeTo = PrinterBook.Format(PrinterBook.LastControlNumber),
    };

    private static void MapPage(WebApplication app)
    {
        app.MapGet("/", (PrinterBook book, IAntiforgery antiforgery, HttpContext http) =>
        {
            var token = antiforgery.GetAndStoreTokens(http);
            return Results.Content(PrinterPage.Render(book, token.FormFieldName, token.RequestToken!), "text/html; charset=utf-8");
        });
        app.MapPost("/behavior", ([FromForm] PrinterMode mode, [FromForm] int delaySeconds, PrinterBook book) =>
        {
            book.Behave(mode, delaySeconds);
            return Results.LocalRedirect("/");
        });
        app.MapPost("/series", ([FromForm] string series, [FromForm] long next, PrinterBook book) =>
        {
            book.Expect(series.Trim(), next);
            return Results.LocalRedirect("/");
        });
    }

    private static bool Matches(string given, string expected) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(expected));
}
