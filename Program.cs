using JavaMaster.Api.Constants;
using JavaMaster.Api.Converters;
using JavaMaster.Api.Data;
using JavaMaster.Api.Services;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);

StreakService.Configure(builder.Configuration["App:TimeZone"]);

builder.Services.AddDbContext<AppDbContext>(o =>
    o.UseSqlServer(builder.Configuration.GetConnectionString("Default")));
    builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
    builder.Services.AddScoped<IAuthCookieService, AuthCookieService>();
    builder.Services.AddHttpContextAccessor();
    builder.Services.AddSingleton<LoginThrottle>();
    builder.Services.AddSingleton<CodeSubmissionLimiter>();
    builder.Services.AddMemoryCache();
    builder.Services.AddSingleton<JavaRunnerService>();
    builder.Services.AddScoped<FriendlyErrorService>();

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.Cookie.Name = "jm.auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing")
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        o.ExpireTimeSpan = TimeSpan.FromDays(7);
        o.SlidingExpiration = true;
    });

// Everything requires a signed-in player unless it is marked [AllowAnonymous]
// (sign up / log in) or is the health probe.
builder.Services.AddAuthorization(o =>
{
    o.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});

var authPermitLimit = builder.Environment.IsEnvironment("Testing") ? 1000 : 10;
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(AuthPolicies.Auth, context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = authPermitLimit,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst
            }));
});

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(o =>
    {
        // Keep bad request bodies in the same { error } shape as every other
        // API error, so the frontend can show a real message.
        o.InvalidModelStateResponseFactory = ApiValidation.InvalidModelState;
    })
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        o.JsonSerializerOptions.Converters.Add(new UtcDateTimeJsonConverter());
    });

builder.Services.AddOpenApi();

var app = builder.Build();

// Say whether code execution is ready before the first learner tries it.
var compilerEnabled = app.Configuration.GetValue<bool>("Practice:EnableCompiler");
var javaRunner = app.Services.GetRequiredService<JavaRunnerService>();
if (!compilerEnabled)
    app.Logger.LogInformation("Practice compiler: disabled.");
else if (javaRunner.CompilerAvailable)
    app.Logger.LogInformation("Practice compiler: enabled ({Javac}).", javaRunner.JavacPath);
else
    app.Logger.LogWarning("Practice compiler: enabled, but javac was not found.");

// Apply migrations and seed data on startup. Integration tests replace the
// database and seed their own data, so they skip this block.
if (!app.Environment.IsEnvironment("Testing"))
{
    using (var scope = app.Services.CreateScope())
    {
        // Different failures need different fixes, so remember which step was
        // running. "Preparing the context" also covers a connection string that
        // exists but cannot be used.
        var stage = "preparing the database context";
        try
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            stage = "applying database migrations";
            await db.Database.MigrateAsync();

            stage = "seeding reference data and the learn path";
            await DbSeeder.SeedAsync(db);

            stage = "seeding lessons";
            await LessonContent.SeedAsync(db);

            stage = "seeding practice content";
            await PracticeContent.SeedAsync(db);

            stage = "seeding test content";
            await TestContent.SeedAsync(db);

            stage = "cleaning up retained data";
            await DataRetention.CleanupAsync(db);
        }
        catch (Exception ex)
        {
            // A missing or misconfigured database is the most common reason the app
            // will not start, so say what to do instead of printing a stack trace.
            ReportStartupFailure(ex, stage);
            Environment.ExitCode = 1;
            return;
        }
    }
}

// Any unexpected exception is logged with its trace id, and the browser gets a
// small JSON error instead of a stack trace or an empty 500 page.
app.Use(async (context, next) =>
{
    try
    {
        await next();
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        // The learner closed the tab. There is nobody left to answer.
    }
    catch (UnauthorizedAccessException) when (!context.Response.HasStarted)
    {
        // The player has no cookie, or the account was deleted / signed out by
        // a password change. Say so instead of turning it into a server error.
        context.Response.Clear();
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new { error = "Please sign in." });
    }
    catch (Exception ex)
    {
        app.Logger.LogError(ex, "Unhandled exception. TraceId: {TraceId}", context.TraceIdentifier);

        // Once bytes are on the wire the response cannot be replaced.
        if (context.Response.HasStarted) throw;

        context.Response.Clear();
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new
        {
            error = "Something went wrong.",
            traceId = context.TraceIdentifier
        });
    }
});

// Actions that return a bare NotFound() (or another empty 4xx) get the same
// { error } shape as the rest of the API, so the frontend always has a message.
app.UseStatusCodePages(async statusCodeContext =>
{
    var context = statusCodeContext.HttpContext;
    if (!context.Request.Path.StartsWithSegments("/api")) return;

    var message = context.Response.StatusCode switch
    {
        400 => "Bad request.",
        401 => "Please sign in.",
        403 => "You do not have access.",
        404 => "Not found.",
        405 => "Method not allowed.",
        _   => "Request failed."
    };

    await context.Response.WriteAsJsonAsync(new
    {
        error = message,
        traceId = context.TraceIdentifier
    });
});

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();

    // While developing, never let the browser cache a page or a script, so an
    // edit shows up on the next refresh instead of the next hard reload.
    app.Use(async (context, next) =>
    {
        context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate, max-age=0";
        context.Response.Headers.Pragma = "no-cache";
        await next();
    });
}

if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
    app.UseHttpsRedirection();

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.MapGet("/health", async (AppDbContext db) =>
{
    try
    {
        if (await db.Database.CanConnectAsync())
            return Results.Ok(new { status = "ok" });
    }
    catch
    {
        // Report an unhealthy database below.
    }

    return Results.Json(new { status = "unavailable" }, statusCode: 503);
}).AllowAnonymous();

app.Run();

static void ReportStartupFailure(Exception ex, string stage)
{
    var sqlNumber = (ex.GetBaseException() as SqlException)?.Number;

    Console.Error.WriteLine();
    Console.Error.WriteLine("  Java Master could not finish starting up.");
    Console.Error.WriteLine($"  Failed while {stage}.");
    Console.Error.WriteLine($"  Error: {ex.GetType().Name}");
    if (sqlNumber.HasValue)
        Console.Error.WriteLine($"  SQL Server error: {sqlNumber}");
    if (sqlNumber is -1 or 2 or 26 or 40 or 53 or 4060 or 10060 or 10061 or 11001 or 18456)
    {
        Console.Error.WriteLine("  Check that SQL Server is running and that the configured instance and credentials are correct.");
    }
    Console.Error.WriteLine();
}

// Used by the integration-test host.
public partial class Program { }
