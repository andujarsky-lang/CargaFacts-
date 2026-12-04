using System.Diagnostics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpinionesExtraccion.Data.Interfaces;
using OpinionesExtraccion.Data.Models.Dw;
using OpinionesExtraccion.Data.Transformers;

namespace OpinionesExtraccion.Worker;

public sealed class Worker : BackgroundService
{
    private readonly ILogger<Worker> _logger;
    private readonly ISurveyCsvRepository _surveyCsvRepository;
    private readonly IWebReviewRepository _webReviewRepository;
    private readonly ISocialCommentApiRepository _socialCommentApiRepository;
    private readonly ITemporaryFileRepository _temporaryFileRepository;
    private readonly IOpinionDwRepository _opinionDwRepository;
    private readonly IHostApplicationLifetime _applicationLifetime;

    public Worker(
        ILogger<Worker> logger,
        ISurveyCsvRepository surveyCsvRepository,
        IWebReviewRepository webReviewRepository,
        ISocialCommentApiRepository socialCommentApiRepository,
        ITemporaryFileRepository temporaryFileRepository,
        IOpinionDwRepository opinionDwRepository,
        IHostApplicationLifetime applicationLifetime)
    {
        _logger = logger;
        _surveyCsvRepository = surveyCsvRepository;
        _webReviewRepository = webReviewRepository;
        _socialCommentApiRepository = socialCommentApiRepository;
        _temporaryFileRepository = temporaryFileRepository;
        _opinionDwRepository = opinionDwRepository;
        _applicationLifetime = applicationLifetime;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var totalStopwatch = Stopwatch.StartNew();

        try
        {
            _logger.LogInformation("=================================================================");
            _logger.LogInformation("  INICIO DEL PROCESO ETL - DIMENSIONES Y FACT TABLE (TVP/MERGE)");
            _logger.LogInformation("=================================================================");

            var results = await Task.WhenAll(
                ProcessSourceAsync(
                    "CSV (Encuestas)",
                    "surveys-csv.json",
                    () => _surveyCsvRepository.GetSurveysAsync(stoppingToken),
                    SurveyTransformer.TransformAll,
                    stoppingToken),
                ProcessSourceAsync(
                    "BD (Reseñas web)",
                    "webreviews-db.json",
                    () => _webReviewRepository.GetWebReviewsAsync(stoppingToken),
                    WebReviewTransformer.TransformAll,
                    stoppingToken),
                ProcessSourceAsync(
                    "API (Redes sociales)",
                    "socialcomments-api.json",
                    () => _socialCommentApiRepository.GetSocialCommentsAsync(stoppingToken),
                    SocialCommentTransformer.TransformAll,
                    stoppingToken));

            totalStopwatch.Stop();
            LogResumen(results, totalStopwatch.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogWarning("El proceso ETL fue cancelado.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Ocurrió un error durante el proceso ETL.");
        }
        finally
        {
            _logger.LogInformation("El proceso finalizará en 10 segundos.");
            await Task.Delay(TimeSpan.FromSeconds(10), CancellationToken.None);
            _applicationLifetime.StopApplication();
        }
    }

    private async Task<EtlLoadResult> ProcessSourceAsync<TSource>(
        string fuente,
        string tempJsonName,
        Func<Task<IReadOnlyList<TSource>>> extractAsync,
        Func<IEnumerable<TSource>, IEnumerable<OpinionDwRecord>> transformAll,
        CancellationToken cancellationToken)
    {
        var result = new EtlLoadResult { Fuente = fuente };
        var stopwatch = Stopwatch.StartNew();

        _logger.LogInformation("[{Fuente}] Iniciando extracción.", fuente);
        var rawRecords = await extractAsync();
        await _temporaryFileRepository.SaveJsonAsync(tempJsonName, rawRecords, cancellationToken);
        result.Procesados = rawRecords.Count;
        _logger.LogInformation("[{Fuente}] Extraídos: {Count}", fuente, rawRecords.Count);

        var transformed = transformAll(rawRecords).ToList();
        int rejectedOnTransform = rawRecords.Count - transformed.Count;

        var batchResult = await _opinionDwRepository.LoadOpinionsBatchAsync(transformed, cancellationToken);

        result.Insertados = batchResult.InsertedRows;
        result.Actualizados = batchResult.UpdatedRows;
        result.Omitidos = batchResult.SkippedRows;
        result.Rechazados = rejectedOnTransform + batchResult.RejectedRows;
        result.ElapsedMs = stopwatch.ElapsedMilliseconds;

        _logger.LogInformation(
            "[{Fuente}] Carga TVP completada en {Ms} ms (Ins: {Ins}, Act: {Act}, Omitidos: {Omit}).",
            fuente, result.ElapsedMs, result.Insertados, result.Actualizados, result.Omitidos);

        return result;
    }

    private void LogResumen(EtlLoadResult[] results, long totalMs)
    {
        int totalProc = 0, totalIns = 0, totalAct = 0, totalOmit = 0, totalRech = 0;

        _logger.LogInformation("==========================================================================================");
        _logger.LogInformation("  RESUMEN DEL PROCESO ETL (DIMENSIONES + FACT TABLE)");
        _logger.LogInformation("==========================================================================================");
        _logger.LogInformation("{Fuente,-22} {Proc,10} {Ins,10} {Act,12} {Omit,10} {Rech,10} {Ms,10}",
            "Fuente", "Procesados", "Insertados", "Actualizados", "Omitidos", "Rechazados", "Tiempo(ms)");
        _logger.LogInformation(new string('-', 90));

        foreach (var r in results)
        {
            _logger.LogInformation("{Fuente,-22} {Proc,10} {Ins,10} {Act,12} {Omit,10} {Rech,10} {Ms,10}",
                r.Fuente, r.Procesados, r.Insertados, r.Actualizados, r.Omitidos, r.Rechazados, r.ElapsedMs);

            totalProc += r.Procesados;
            totalIns += r.Insertados;
            totalAct += r.Actualizados;
            totalOmit += r.Omitidos;
            totalRech += r.Rechazados;
        }

        _logger.LogInformation(new string('-', 90));
        _logger.LogInformation("{Fuente,-22} {Proc,10} {Ins,10} {Act,12} {Omit,10} {Rech,10} {Ms,10}",
            "TOTAL", totalProc, totalIns, totalAct, totalOmit, totalRech, totalMs);
        _logger.LogInformation("==========================================================================================");
    }
}
