# Sistema de Análisis de Opiniones de Clientes — Proceso ETL en .NET

**Estudiante:** Sky Luisahanie Andujar Victorino  
**Matrícula:** 2025-1063  
**Asignatura:** Electiva 1 (Big Data)  
**Profesor:** Francis Ramírez  
**Sección:** #5  

---

## Descripción del Proyecto

Solución ETL en .NET 9 para alimentar el Data Warehouse **`AnalisisOpinionesdb`** en SQL Server, integrando tres fuentes heterogéneas:
1. **Encuestas internas:** Archivo CSV (`surveys_part1.csv`).
2. **Reseñas web:** Base de datos relacional (`WebReviews`).
3. **Redes sociales:** Comentarios vía API REST en ASP.NET Core (`GET /api/socialcomments`).

La carga de dimensiones y la tabla de hechos (`fact.Opinion`) se realiza mediante **ADO.NET (`Microsoft.Data.SqlClient` + `System.Data.DataTable`)** enviando lotes completos a SQL Server a través de un **Table-Valued Parameter (TVP)** y aplicando carga incremental con **`MERGE`**, garantizando que solo se inserten registros nuevos o se actualicen los modificados.

---

## Arquitectura de la Solución

```text
OpinionesExtraccion-Sky/
├── OpinionesExtraccion.Api/              # Web API REST para comentarios sociales
├── OpinionesExtraccion.Data/             # Modelos, Interfaces, Repositorios y Transformers
│   ├── Interfaces/                       # Contratos (IOpinionDwRepository, etc.)
│   ├── Models/Dw/                        # OpinionDwRecord, BatchLoadResult, EtlLoadResult
│   ├── Repositories/Dw/                  # OpinionDwRepository (ADO.NET + DataTable + TVP)
│   └── Transformers/                     # Limpieza y mapeo por fuente
├── OpinionesExtraccion.Worker/           # Orquestador paralelo del proceso ETL
└── 4_Carga_Facts_TVP_Indices.sql         # Índices, TVP Type_OpinionBatch y MERGE incremental
```

---

## Optimización e Integridad en SQL Server (`4_Carga_Facts_TVP_Indices.sql`)

- **Índices no agrupados:**
  - `IX_Opiniones_ExtraccionETL` sobre la tabla transaccional `dbo.Opiniones`.
  - `IX_fact_Opinion_Dimensiones` (Covering Index) sobre `fact.Opinion` cubriendo las 5 llaves dimensionales y `PuntajeSatisfaccion`.
- **Table-Valued Parameter (`fact.Type_OpinionBatch`):** con clave primaria `(SistemaOrigen, IdOpinionOriginal)` para impedir duplicados dentro del lote.
- **Procedimiento `fact.usp_LoadFactOpinionesBatch`:** inserta en bloque las dimensiones faltantes (`dim.Cliente`, `dim.Producto`), ejecuta `MERGE` sobre `fact.Opinion` dentro de una transacción (`SET XACT_ABORT ON`, `TRY/CATCH` con `ROLLBACK`) y devuelve los contadores de insertados, actualizados y omitidos.

---

## Ejecución

1. Ejecutar `4_Carga_Facts_TVP_Indices.sql` en SQL Server Management Studio sobre `AnalisisOpinionesdb`.
2. Iniciar la API:
   ```bash
   cd OpinionesExtraccion.Api
   dotnet run
   ```
3. Ejecutar el Worker:
   ```bash
   cd OpinionesExtraccion.Worker
   dotnet run
   ```

## Repositorio

https://github.com/andujarsky-lang/CargaFacts-.git
