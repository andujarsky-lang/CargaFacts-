using OpinionesExtraccion.Data.Models.Dw;

namespace OpinionesExtraccion.Data.Interfaces;

public interface IOpinionDwRepository
{
    Task<BatchLoadResult> LoadOpinionsBatchAsync(
        IReadOnlyCollection<OpinionDwRecord> records,
        CancellationToken cancellationToken = default);
}
