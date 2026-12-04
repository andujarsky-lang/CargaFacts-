-- Script de Carga de Tabla de Hechos (fact.Opinion) con TVP, MERGE e Índices
-- Estudiante: Sky Luisahanie Andujar Victorino (2025-1063)

USE AnalisisOpinionesdb;
GO

-- 1. Índices de rendimiento (BD origen y tabla de hechos)

IF OBJECT_ID('dbo.Opiniones', 'U') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.indexes
       WHERE name = 'IX_Opiniones_ExtraccionETL'
         AND object_id = OBJECT_ID('dbo.Opiniones')
   )
BEGIN
    CREATE NONCLUSTERED INDEX IX_Opiniones_ExtraccionETL
    ON dbo.Opiniones (Fecha, IdProducto, IdCliente, IdFuente)
    INCLUDE (IdOpinion, Comentario);
END;
GO

IF OBJECT_ID('fact.Opinion', 'U') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.indexes
       WHERE name = 'IX_fact_Opinion_Dimensiones'
         AND object_id = OBJECT_ID('fact.Opinion')
   )
BEGIN
    CREATE NONCLUSTERED INDEX IX_fact_Opinion_Dimensiones
    ON fact.Opinion (FechaKey, ClienteKey, ProductoKey, FuenteKey, ClasificacionKey)
    INCLUDE (PuntajeSatisfaccion, SistemaOrigen, IdOpinionOriginal);
END;
GO

-- 2. Tipo de tabla definido por el usuario (TVP)

IF OBJECT_ID('fact.usp_LoadFactOpinionesBatch', 'P') IS NOT NULL
    DROP PROCEDURE fact.usp_LoadFactOpinionesBatch;
GO

IF TYPE_ID(N'fact.Type_OpinionBatch') IS NOT NULL
    DROP TYPE fact.Type_OpinionBatch;
GO

CREATE TYPE fact.Type_OpinionBatch AS TABLE (
    SistemaOrigen        VARCHAR(50)   NOT NULL,
    IdOpinionOriginal    VARCHAR(50)   NOT NULL,
    FechaKey             INT           NOT NULL,
    IdClienteOriginal    VARCHAR(50)   NULL,
    IdProductoOriginal   VARCHAR(50)   NOT NULL,
    Plataforma           NVARCHAR(50)  NOT NULL,
    ClasificacionKey     INT           NOT NULL,
    Comentario           NVARCHAR(MAX) NOT NULL,
    PuntajeSatisfaccion  TINYINT       NULL,
    PRIMARY KEY (SistemaOrigen, IdOpinionOriginal)
);
GO

-- 3. Procedimiento almacenado de carga incremental (solo nuevos y actualizados)

CREATE OR ALTER PROCEDURE fact.usp_LoadFactOpinionesBatch
    @Opiniones     fact.Type_OpinionBatch READONLY,
    @Success       BIT OUTPUT,
    @Message       NVARCHAR(500) OUTPUT,
    @InsertedRows  INT OUTPUT,
    @UpdatedRows   INT OUTPUT,
    @SkippedRows   INT OUTPUT,
    @ErrorCode     INT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SET @Success = 0;
    SET @Message = N'';
    SET @InsertedRows = 0;
    SET @UpdatedRows = 0;
    SET @SkippedRows = 0;
    SET @ErrorCode = 0;

    BEGIN TRY
        DECLARE @BatchCount INT = (SELECT COUNT(*) FROM @Opiniones);
        IF @BatchCount = 0
        BEGIN
            SET @Success = 1;
            SET @Message = N'Lote vacío: no había registros por procesar.';
            RETURN;
        END

        BEGIN TRANSACTION;

        -- Asegurar miembro anónimo en dim.Cliente
        IF NOT EXISTS (SELECT 1 FROM dim.Cliente WHERE ClienteKey = -1)
        BEGIN
            SET IDENTITY_INSERT dim.Cliente ON;
            INSERT INTO dim.Cliente (ClienteKey, SistemaOrigen, IdClienteOriginal, Nombre)
            VALUES (-1, 'Desconocido', 'Desconocido', N'Cliente anónimo');
            SET IDENTITY_INSERT dim.Cliente OFF;
        END

        -- Cargar clientes nuevos del lote antes del Fact
        INSERT INTO dim.Cliente (SistemaOrigen, IdClienteOriginal)
        SELECT DISTINCT
            op.SistemaOrigen,
            LTRIM(RTRIM(op.IdClienteOriginal))
        FROM @Opiniones op
        WHERE op.IdClienteOriginal IS NOT NULL
          AND LTRIM(RTRIM(op.IdClienteOriginal)) <> ''
          AND NOT EXISTS (
              SELECT 1
              FROM dim.Cliente c
              WHERE c.SistemaOrigen = op.SistemaOrigen
                AND c.IdClienteOriginal = LTRIM(RTRIM(op.IdClienteOriginal))
          );

        -- Cargar productos nuevos del lote antes del Fact
        INSERT INTO dim.Producto (SistemaOrigen, IdProductoOriginal)
        SELECT DISTINCT
            op.SistemaOrigen,
            LTRIM(RTRIM(op.IdProductoOriginal))
        FROM @Opiniones op
        WHERE LTRIM(RTRIM(op.IdProductoOriginal)) <> ''
          AND NOT EXISTS (
              SELECT 1
              FROM dim.Producto p
              WHERE p.SistemaOrigen = op.SistemaOrigen
                AND p.IdProductoOriginal = LTRIM(RTRIM(op.IdProductoOriginal))
          );

        -- Carga incremental en fact.Opinion usando MERGE (solo inserta nuevos o actualiza modificados)
        DECLARE @Actions TABLE (ActionType NVARCHAR(10));

        ;WITH SourceData AS (
            SELECT
                op.SistemaOrigen,
                op.IdOpinionOriginal,
                d.FechaKey,
                COALESCE(c.ClienteKey, -1) AS ClienteKey,
                p.ProductoKey,
                f.FuenteKey,
                s.ClasificacionKey,
                LTRIM(RTRIM(op.Comentario)) AS Comentario,
                op.PuntajeSatisfaccion
            FROM @Opiniones op
            INNER JOIN dim.Fecha d
                ON d.FechaKey = op.FechaKey
            INNER JOIN dim.Producto p
                ON p.SistemaOrigen = op.SistemaOrigen
               AND p.IdProductoOriginal = LTRIM(RTRIM(op.IdProductoOriginal))
            INNER JOIN dim.Fuente f
                ON f.SistemaOrigen = op.SistemaOrigen
               AND f.Plataforma = op.Plataforma
            INNER JOIN dim.Clasificacion s
                ON s.ClasificacionKey = op.ClasificacionKey
            LEFT JOIN dim.Cliente c
                ON c.SistemaOrigen = op.SistemaOrigen
               AND c.IdClienteOriginal = LTRIM(RTRIM(op.IdClienteOriginal))
            WHERE LEN(LTRIM(RTRIM(op.Comentario))) > 0
              AND (op.PuntajeSatisfaccion IS NULL OR op.PuntajeSatisfaccion BETWEEN 1 AND 5)
        )
        MERGE fact.Opinion AS target
        USING SourceData AS source
           ON target.SistemaOrigen = source.SistemaOrigen
          AND target.IdOpinionOriginal = source.IdOpinionOriginal
        WHEN MATCHED AND (
               target.FechaKey <> source.FechaKey
            OR target.ClienteKey <> source.ClienteKey
            OR target.ProductoKey <> source.ProductoKey
            OR target.FuenteKey <> source.FuenteKey
            OR target.ClasificacionKey <> source.ClasificacionKey
            OR target.Comentario <> source.Comentario
            OR ISNULL(target.PuntajeSatisfaccion, 0) <> ISNULL(source.PuntajeSatisfaccion, 0)
        ) THEN
            UPDATE SET
                target.FechaKey = source.FechaKey,
                target.ClienteKey = source.ClienteKey,
                target.ProductoKey = source.ProductoKey,
                target.FuenteKey = source.FuenteKey,
                target.ClasificacionKey = source.ClasificacionKey,
                target.Comentario = source.Comentario,
                target.PuntajeSatisfaccion = source.PuntajeSatisfaccion,
                target.FechaCarga = SYSUTCDATETIME()
        WHEN NOT MATCHED BY TARGET THEN
            INSERT (
                SistemaOrigen, IdOpinionOriginal, FechaKey, ClienteKey,
                ProductoKey, FuenteKey, ClasificacionKey, Comentario, PuntajeSatisfaccion
            )
            VALUES (
                source.SistemaOrigen, source.IdOpinionOriginal, source.FechaKey, source.ClienteKey,
                source.ProductoKey, source.FuenteKey, source.ClasificacionKey, source.Comentario, source.PuntajeSatisfaccion
            )
        OUTPUT $action INTO @Actions(ActionType);

        SELECT
            @InsertedRows = ISNULL(SUM(CASE WHEN ActionType = 'INSERT' THEN 1 ELSE 0 END), 0),
            @UpdatedRows  = ISNULL(SUM(CASE WHEN ActionType = 'UPDATE' THEN 1 ELSE 0 END), 0)
        FROM @Actions;

        SET @SkippedRows = @BatchCount - (@InsertedRows + @UpdatedRows);

        COMMIT TRANSACTION;

        SET @Success = 1;
        SET @Message = N'Carga incremental de fact.Opinion completada con TVP.';
    END TRY
    BEGIN CATCH
        IF @@TRANCOUNT > 0
            ROLLBACK TRANSACTION;

        SET @Success = 0;
        SET @Message = ERROR_MESSAGE();
        SET @ErrorCode = ERROR_NUMBER();
    END CATCH
END;
GO

-- 4. Consultas de verificación y prueba de índice (Plan de Ejecución)
/*
SELECT 'dim.Cliente' AS Tabla, COUNT(*) AS Registros FROM dim.Cliente
UNION ALL SELECT 'dim.Producto', COUNT(*) FROM dim.Producto
UNION ALL SELECT 'dim.Fuente', COUNT(*) FROM dim.Fuente
UNION ALL SELECT 'dim.Clasificacion', COUNT(*) FROM dim.Clasificacion
UNION ALL SELECT 'dim.Fecha', COUNT(*) FROM dim.Fecha
UNION ALL SELECT 'fact.Opinion', COUNT(*) FROM fact.Opinion;

SELECT TOP 15 * FROM fact.Opinion ORDER BY OpinionKey;

-- Consulta para comprobar el uso del índice IX_fact_Opinion_Dimensiones (activar Plan de Ejecución en SSMS)
SELECT FechaKey, ProductoKey, FuenteKey, AVG(CAST(PuntajeSatisfaccion AS DECIMAL(10,2))) AS Promedio
FROM fact.Opinion
WHERE FechaKey BETWEEN 20250101 AND 20251231
GROUP BY FechaKey, ProductoKey, FuenteKey;
*/
