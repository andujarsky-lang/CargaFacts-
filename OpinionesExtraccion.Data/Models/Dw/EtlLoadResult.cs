namespace OpinionesExtraccion.Data.Models.Dw;

public class EtlLoadResult
{
    public string Fuente { get; set; } = string.Empty;
    public int Procesados { get; set; }
    public int Insertados { get; set; }
    public int Actualizados { get; set; }
    public int Omitidos { get; set; }
    public int Duplicados { get; set; }
    public int Rechazados { get; set; }
    public long ElapsedMs { get; set; }
}
