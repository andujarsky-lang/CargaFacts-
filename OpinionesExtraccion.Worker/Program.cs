using Microsoft.Extensions.Hosting;
using OpinionesExtraccion.Data.Interfaces;
using OpinionesExtraccion.Data.Repositories.Api;
using OpinionesExtraccion.Data.Repositories.Csv;
using OpinionesExtraccion.Data.Repositories.Db;
using OpinionesExtraccion.Data.Repositories.Dw;
using OpinionesExtraccion.Data.Repositories.Files;
using OpinionesExtraccion.Worker;

var builder = Host.CreateApplicationBuilder(args);

var configuration = builder.Configuration;

var connectionString = configuration.GetConnectionString("AnalisisOpinionesDb");
if (string.IsNullOrWhiteSpace(connectionString))
    throw new InvalidOperationException("No se encontró la cadena de conexión AnalisisOpinionesDb.");

builder.Services.AddSingleton<IWebReviewRepository>(_ =>
    new WebReviewRepository(connectionString));

builder.Services.AddSingleton<IOpinionDwRepository>(_ =>
    new OpinionDwRepository(connectionString));

var apiBaseUrl = configuration["ApiSettings:BaseUrl"];
if (string.IsNullOrWhiteSpace(apiBaseUrl))
    throw new InvalidOperationException("No se encontró ApiSettings:BaseUrl.");

builder.Services.AddHttpClient<ISocialCommentApiRepository, SocialCommentApiRepository>(client =>
{
    client.BaseAddress = new Uri(apiBaseUrl);
    client.Timeout = TimeSpan.FromSeconds(60);
});

var csvRelativePath = configuration["CsvSettings:SurveysPath"];
if (string.IsNullOrWhiteSpace(csvRelativePath))
    throw new InvalidOperationException("No se encontró CsvSettings:SurveysPath.");

builder.Services.AddSingleton<ISurveyCsvRepository>(serviceProvider =>
{
    var environment = serviceProvider.GetRequiredService<IHostEnvironment>();
    var resolvedPath = ResolveCsvPath(environment.ContentRootPath, csvRelativePath);
    return new SurveyCsvRepository(resolvedPath);
});

var tempDirectory = configuration["TemporaryFiles:Directory"];
if (string.IsNullOrWhiteSpace(tempDirectory))
    throw new InvalidOperationException("No se encontró TemporaryFiles:Directory.");

builder.Services.AddSingleton<ITemporaryFileRepository>(serviceProvider =>
{
    var environment = serviceProvider.GetRequiredService<IHostEnvironment>();
    var fullPath = Path.Combine(environment.ContentRootPath, tempDirectory);
    return new JsonTemporaryFileRepository(fullPath);
});

builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();

static string ResolveCsvPath(string contentRoot, string configuredPath)
{
    string primary = Path.GetFullPath(Path.Combine(contentRoot, configuredPath));
    if (File.Exists(primary))
        return primary;

    string fileName = Path.GetFileName(configuredPath);
    string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    if (Directory.Exists(downloads))
    {
        try
        {
            foreach (var dir in new DirectoryInfo(downloads).GetDirectories("*Opiniones de Clientes*").OrderByDescending(d => d.Name))
            {
                string candidate = Path.Combine(dir.FullName, fileName);
                if (File.Exists(candidate))
                    return candidate;
            }
        }
        catch
        {
        }
    }

    return primary;
}
