namespace OpinionesExtraccion.Data.Models.Dw;

public class BatchLoadResult
{
    public bool Success { get; set; }
    public string Message { get; set; } = string.Empty;
    public int ErrorCode { get; set; }
    public int InsertedRows { get; set; }
    public int UpdatedRows { get; set; }
    public int SkippedRows { get; set; }
    public int RejectedRows { get; set; }
}
