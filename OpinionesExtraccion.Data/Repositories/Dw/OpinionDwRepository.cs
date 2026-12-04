using System.Data;
using Microsoft.Data.SqlClient;
using OpinionesExtraccion.Data.Interfaces;
using OpinionesExtraccion.Data.Models.Dw;

namespace OpinionesExtraccion.Data.Repositories.Dw;

public class OpinionDwRepository : IOpinionDwRepository
{
    private readonly string _connectionString;

    public OpinionDwRepository(string connectionString)
    {
        _connectionString = connectionString;
    }

    public async Task<BatchLoadResult> LoadOpinionsBatchAsync(
        IReadOnlyCollection<OpinionDwRecord> records,
        CancellationToken cancellationToken = default)
    {
        if (records == null || records.Count == 0)
        {
            return new BatchLoadResult
            {
                Success = true,
                Message = "No hay registros para procesar; se omitió la conexión a la base de datos."
            };
        }

        // Filtrar inválidos y evitar duplicados en el mismo lote antes de enviarlo al TVP
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var validRecords = new List<OpinionDwRecord>(records.Count);
        int rejectedCount = 0;

        foreach (var record in records)
        {
            if (string.IsNullOrWhiteSpace(record.SistemaOrigen) ||
                string.IsNullOrWhiteSpace(record.IdOpinionOriginal) ||
                string.IsNullOrWhiteSpace(record.IdProductoOriginal) ||
                string.IsNullOrWhiteSpace(record.Comentario) ||
                record.Fecha == default)
            {
                rejectedCount++;
                continue;
            }

            string naturalKey = $"{record.SistemaOrigen.Trim()}|{record.IdOpinionOriginal.Trim()}";
            if (!seenKeys.Add(naturalKey))
            {
                rejectedCount++;
                continue;
            }

            validRecords.Add(record);
        }

        if (validRecords.Count == 0)
        {
            return new BatchLoadResult
            {
                Success = true,
                Message = "Todos los registros del lote fueron descartados en validación previa.",
                RejectedRows = rejectedCount
            };
        }

        DataTable table = BuildOpinionDataTable(validRecords);

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = new SqlCommand("fact.usp_LoadFactOpinionesBatch", connection)
        {
            CommandType = CommandType.StoredProcedure,
            CommandTimeout = 300
        };

        var tvpParam = cmd.Parameters.AddWithValue("@Opiniones", table);
        tvpParam.SqlDbType = SqlDbType.Structured;
        tvpParam.TypeName = "fact.Type_OpinionBatch";

        var successParam = new SqlParameter("@Success", SqlDbType.Bit) { Direction = ParameterDirection.Output };
        var messageParam = new SqlParameter("@Message", SqlDbType.NVarChar, 500) { Direction = ParameterDirection.Output };
        var insertedParam = new SqlParameter("@InsertedRows", SqlDbType.Int) { Direction = ParameterDirection.Output };
        var updatedParam = new SqlParameter("@UpdatedRows", SqlDbType.Int) { Direction = ParameterDirection.Output };
        var skippedParam = new SqlParameter("@SkippedRows", SqlDbType.Int) { Direction = ParameterDirection.Output };
        var errorCodeParam = new SqlParameter("@ErrorCode", SqlDbType.Int) { Direction = ParameterDirection.Output };

        cmd.Parameters.Add(successParam);
        cmd.Parameters.Add(messageParam);
        cmd.Parameters.Add(insertedParam);
        cmd.Parameters.Add(updatedParam);
        cmd.Parameters.Add(skippedParam);
        cmd.Parameters.Add(errorCodeParam);

        await cmd.ExecuteNonQueryAsync(cancellationToken);

        bool success = successParam.Value is bool b && b;
        string message = messageParam.Value as string ?? string.Empty;
        int inserted = insertedParam.Value is int i ? i : 0;
        int updated = updatedParam.Value is int u ? u : 0;
        int skipped = skippedParam.Value is int s ? s : 0;
        int errorCode = errorCodeParam.Value is int e ? e : 0;

        if (!success)
        {
            throw new InvalidOperationException($"Error SQL ({errorCode}) al cargar fact.Opinion: {message}");
        }

        return new BatchLoadResult
        {
            Success = true,
            Message = message,
            ErrorCode = errorCode,
            InsertedRows = inserted,
            UpdatedRows = updated,
            SkippedRows = skipped,
            RejectedRows = rejectedCount
        };
    }

    private static DataTable BuildOpinionDataTable(IEnumerable<OpinionDwRecord> records)
    {
        var table = new DataTable();
        table.Columns.Add("SistemaOrigen", typeof(string));
        table.Columns.Add("IdOpinionOriginal", typeof(string));
        table.Columns.Add("FechaKey", typeof(int));
        table.Columns.Add("IdClienteOriginal", typeof(string));
        table.Columns.Add("IdProductoOriginal", typeof(string));
        table.Columns.Add("Plataforma", typeof(string));
        table.Columns.Add("ClasificacionKey", typeof(int));
        table.Columns.Add("Comentario", typeof(string));
        table.Columns.Add("PuntajeSatisfaccion", typeof(byte));

        foreach (var item in records)
        {
            int fechaKey = int.Parse(item.Fecha.ToString("yyyyMMdd"));
            object clienteVal = string.IsNullOrWhiteSpace(item.IdClienteOriginal)
                ? DBNull.Value
                : item.IdClienteOriginal.Trim();
            object puntajeVal = item.PuntajeSatisfaccion is >= 1 and <= 5
                ? (byte)item.PuntajeSatisfaccion.Value
                : DBNull.Value;

            table.Rows.Add(
                item.SistemaOrigen.Trim(),
                item.IdOpinionOriginal.Trim(),
                fechaKey,
                clienteVal,
                item.IdProductoOriginal.Trim(),
                item.Plataforma.Trim(),
                item.ClasificacionKey,
                item.Comentario.Trim(),
                puntajeVal);
        }

        return table;
    }
}
