using Serilog;
using TrueTally.Api.Logging;

var builder = WebApplication.CreateBuilder(args);

var logDirectory = TrueTallyLogging.ResolveLogDirectory(builder.Configuration);
builder.Logging.ClearProviders();
builder.Host.UseSerilog((_, configuration) =>
    TrueTallyLogging.Configure(configuration, logDirectory));

var app = builder.Build();
app.Run();
