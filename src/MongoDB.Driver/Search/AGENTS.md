---
area: Atlas Search & Vector Search
scope: ["src/MongoDB.Driver/Search/**/*.cs"]
reviewer-agent: search-reviewer
adjacent-areas: [Driver root (aggregation fluent + index helpers)]
---

# Atlas Search & Vector Search — AGENTS.md

Atlas Search indexes and the `$vectorSearch` stage. There are no builders for `$search` and `$searchMeta`: write those stages as a `BsonDocument`. Atlas-only — there is no local MongoDB equivalent. All tests gated by `ATLAS_SEARCH_TESTS_ENABLED` and `ATLAS_SEARCH_URI`.

## Search indexes

Index management goes through `IMongoCollection<T>.SearchIndexes` (`IMongoSearchIndexManager`, in this folder).

Index helpers live at the root of `src/MongoDB.Driver/`: the non-generic `CreateSearchIndexModel`, plus the generic `CreateVectorSearchIndexModel<TDocument>` and `CreateAutoEmbeddingVectorSearchIndexModel<TDocument>` (both inheriting `CreateVectorSearchIndexModelBase<TDocument>`), and `SearchIndexType`.

## Vector search

The stage is `IAggregateFluent<T>.VectorSearch(path, queryVector, limit, options)`.

Key types, all at the driver root:

- `QueryVector` — two ways in:
  - **Implicit conversions** (common case): from `double[]` / `float[]` / `int[]` for raw numeric arrays, from `ReadOnlyMemory<double|float|int>` for memory shapes, from `BinaryVectorInt8` / `BinaryVectorFloat32` / `BinaryVectorPackedBit` for the typed BinaryVector encodings, or from `string` for Atlas auto-embedding. The array forms route through a `private QueryVector(BsonArray)` ctor — there is no `public QueryVector(double[])` overload, so `new QueryVector(myDoubleArray)` does **not** compile; use the implicit conversion (or pass the array in to a method that accepts `QueryVector`).
  - **Explicit constructors** are limited to: `string` (auto-embedding), `BsonBinaryData` (the one input shape with **no** implicit conversion — must be called explicitly), and the three `ReadOnlyMemory<double|float|int>` overloads.

  See `src/MongoDB.Driver/QueryVector.cs` for the authoritative constructor list.
- `VectorSearchOptions<TDocument>` — carries `Filter` (a `FilterDefinition<TDocument>` pre-filter), `NestedFilter`, `NumberOfCandidates` (search-set size for ANN), `Exact` (true → ENN, ignores candidates), plus `IndexName`, `AutoEmbeddingModelName`, `ReturnStoredSource`, and `EmbeddedScoreMode`.

Tuning rule: for approximate (ANN) searches `NumberOfCandidates` should be much larger than `Limit` — typical ratio 10×–20×. `Exact = true` switches to exact nearest-neighbor and ignores `NumberOfCandidates`.

## Common pitfalls

- **`$search` and `$vectorSearch` must be the first stage** in the pipeline. The driver doesn't enforce this — Atlas does, with an error that's easy to misread.
- **Index naming.** The `index` field refers to an Atlas Search index by name, not a MongoDB collection name. Wrong index → empty results, no error.
- **`NumberOfCandidates` < `Limit`.** Approximate search degrades silently to lower-quality results. The driver doesn't validate the relationship.
- **Atlas-only.** Tests gated by `ATLAS_SEARCH_TESTS_ENABLED` exist to keep local CI runs green.

## How to test

```bash
ATLAS_SEARCH_TESTS_ENABLED=true ATLAS_SEARCH_URI=<atlas-uri> \
  dotnet test tests/MongoDB.Driver.Tests/MongoDB.Driver.Tests.csproj -f net10.0 \
  --filter "FullyQualifiedName~Search"
```

Index-helper tests additionally require `ATLAS_SEARCH_INDEX_HELPERS_TESTS_ENABLED=true`. See the env-var table in the root `AGENTS.md`.

Where index management is being changed without an Atlas environment available, **stop and ask** — local MongoDB cannot fake the search index API.
