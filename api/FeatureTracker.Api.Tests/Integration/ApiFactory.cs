using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace FeatureTracker.Api.Tests.Integration;

/// <summary>
/// Runs the real API in memory for tests (B12): the real <c>Program.cs</c>,
/// middleware and endpoints, with one thing swapped: the database it talks to.
/// </summary>
/// <remarks>
/// <para>
/// <c>WebApplicationFactory&lt;Program&gt;</c> starts the app inside the test
/// process. <c>CreateClient()</c> returns an <c>HttpClient</c> whose requests
/// go straight into the app, with no network and no port. They still pass
/// through routing, middleware and serialization exactly as a real request
/// would, which is what makes these integration tests and not unit tests.
/// </para>
/// <para>
/// The Next.js comparison: your M5 action tests called the server action as
/// a function with a faked session. This goes one layer further out: a real
/// HTTP request to a real endpoint, the same way the phone will call it.
/// </para>
/// <para>
/// <c>Program</c> is the class the compiler generates for <c>Program.cs</c>'s
/// top-level statements. In .NET 10 it's public, so the tests can name it.
/// </para>
/// </remarks>
/// <param name="connectionString">The database the app talks to.</param>
/// <param name="configureServices">
/// Optional: replace app services for one test, after the app registered
/// its own. M3 uses it to swap the real clock for a fake one.
/// </param>
public sealed class ApiFactory(string connectionString, Action<IServiceCollection>? configureServices = null)
    : WebApplicationFactory<Program>
{
    // Called while the app is being built, before Program.cs's code reads
    // its configuration.
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Testing", not "Development": appsettings.Development.json (your
        // Docker database, SQL logging) isn't loaded, so a test can never
        // touch your dev data by accident.
        builder.UseEnvironment("Testing");

        // Adds ConnectionStrings:Default to the app's configuration, with
        // higher priority than the appsettings files. Program.cs reads it
        // when the first AppDbContext is created.
        builder.UseSetting("ConnectionStrings:Default", connectionString);

        // Give every test request a client IP address (see TestClientIp below).
        builder.ConfigureServices(services => services.AddSingleton<IStartupFilter, TestClientIp>());

        // ConfigureTestServices runs after Program.cs's registrations, so a
        // service registered here replaces the app's own.
        if (configureServices is not null)
        {
            builder.ConfigureTestServices(configureServices);
        }
    }
}

/// <summary>
/// Sets each test request's client IP address, which the per-IP rate limits
/// read (M5, S17). In-memory test requests have no address at all, so
/// without this every registration in every test would share one
/// <c>ip:unknown</c> counter and hit the 5-per-hour sign-up limit.
/// </summary>
/// <remarks>
/// A test that needs a specific address sends it in the test-only header
/// <c>X-Test-Client-IP</c>; every other request gets a random one. This
/// exists only in the test project: the real API never reads any header
/// for the IP, which is the point of S17.
/// <para>
/// An <c>IStartupFilter</c> adds middleware at the very start of the app's
/// pipeline, before anything else reads the request.
/// </para>
/// </remarks>
internal sealed class TestClientIp : IStartupFilter
{
    public const string Header = "X-Test-Client-IP";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            context.Connection.RemoteIpAddress =
                context.Request.Headers.TryGetValue(Header, out var value) && IPAddress.TryParse(value, out var address)
                    ? address
                    : RandomAddress();
            return nextMiddleware(context);
        });
        next(app);
    };

    // 198.18.0.0/15 is reserved for testing (RFC 2544), so these never
    // look like a real client.
    private static IPAddress RandomAddress() =>
        new([198, (byte)(18 + Random.Shared.Next(2)), (byte)Random.Shared.Next(256), (byte)Random.Shared.Next(1, 255)]);
}
