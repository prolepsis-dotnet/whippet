/* Copyright 2010-present MongoDB Inc.
*
* Licensed under the Apache License, Version 2.0 (the "License");
* you may not use this file except in compliance with the License.
* You may obtain a copy of the License at
*
* http://www.apache.org/licenses/LICENSE-2.0
*
* Unless required by applicable law or agreed to in writing, software
* distributed under the License is distributed on an "AS IS" BASIS,
* WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
* See the License for the specific language governing permissions and
* limitations under the License.
*/

using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Whippet.Core.Misc;
using MongoDB.Whippet.Linq.Linq3Implementation;
using MongoDB.Whippet.Linq.Linq3Implementation.Translators;

namespace MongoDB.Whippet.Tests.Linq
{
    // The driver no longer has these members. The tests in this folder use them to reach the LINQ translators, and this file goes when they go.
    // from PipelineStageDefinitionBuilder
    internal static class LinqPipelineStages
    {
        public static PipelineStageDefinition<TInput, TOutput> Bucket<TInput, TValue, TOutput>(
            Expression<Func<TInput, TValue>> groupBy,
            IEnumerable<TValue> boundaries,
            Expression<Func<IGrouping<TValue, TInput>, TOutput>> output,
            AggregateBucketOptions<TValue> options = null)
        {
            Ensure.IsNotNull(groupBy, nameof(groupBy));
            Ensure.IsNotNull(output, nameof(output));
            return new BucketWithOutputExpressionStageDefinition<TInput, TValue, TOutput>(groupBy, boundaries, output, options);
        }

        public static PipelineStageDefinition<TInput, TOutput> BucketAuto<TInput, TValue, TOutput>(
            Expression<Func<TInput, TValue>> groupBy,
            int buckets,
            Expression<Func<IGrouping<AggregateBucketAutoResultId<TValue>, TInput>, TOutput>> output,
            AggregateBucketAutoOptions options = null)
        {
            Ensure.IsNotNull(groupBy, nameof(groupBy));
            Ensure.IsNotNull(output, nameof(output));
            return new BucketAutoWithOutputExpressionStageDefinition<TInput, TValue, TOutput>(groupBy, buckets, output, options);
        }

        public static PipelineStageDefinition<TInput, TOutput> Group<TInput, TValue, TOutput>(
            Expression<Func<TInput, TValue>> value,
            Expression<Func<IGrouping<TValue, TInput>, TOutput>> group)
        {
            Ensure.IsNotNull(value, nameof(value));
            Ensure.IsNotNull(group, nameof(group));
            return new GroupWithOutputExpressionStageDefinition<TInput, TValue, TOutput>(value, group);
        }

        public static PipelineStageDefinition<TInput, TOutput> Lookup<TInput, TForeignDocument, TOutput>(
            IMongoCollection<TForeignDocument> foreignCollection,
            Expression<Func<TInput, object>> localField,
            Expression<Func<TForeignDocument, object>> foreignField,
            Expression<Func<TOutput, object>> @as,
            AggregateLookupOptions<TForeignDocument, TOutput> options = null)
        {
            Ensure.IsNotNull(localField, nameof(localField));
            Ensure.IsNotNull(foreignField, nameof(foreignField));
            Ensure.IsNotNull(@as, nameof(@as));
            return PipelineStageDefinitionBuilder.Lookup(
                foreignCollection,
                new ExpressionFieldDefinition<TInput>(localField),
                new ExpressionFieldDefinition<TForeignDocument>(foreignField),
                new ExpressionFieldDefinition<TOutput>(@as),
                options);
        }

        public static PipelineStageDefinition<TInput, TOutput> Lookup<TInput, TForeignDocument, TAsElement, TAs, TOutput>(
            IMongoCollection<TForeignDocument> foreignCollection,
            BsonDocument let,
            PipelineDefinition<TForeignDocument, TAsElement> lookupPipeline,
            Expression<Func<TOutput, TAs>> @as,
            AggregateLookupOptions<TForeignDocument, TOutput> options = null)
            where TAs : IEnumerable<TAsElement>
        {
            Ensure.IsNotNull(foreignCollection, nameof(foreignCollection));
            Ensure.IsNotNull(lookupPipeline, nameof(lookupPipeline));
            Ensure.IsNotNull(@as, nameof(@as));

            return PipelineStageDefinitionBuilder.Lookup<TInput, TForeignDocument, TAsElement, TAs, TOutput>(
                foreignCollection,
                let,
                lookupPipeline,
                new ExpressionFieldDefinition<TOutput, TAs>(@as));
        }

        public static PipelineStageDefinition<TInput, TInput> Match<TInput>(
            Expression<Func<TInput, bool>> filter)
        {
            Ensure.IsNotNull(filter, nameof(filter));
            return PipelineStageDefinitionBuilder.Match(new ExpressionFilterDefinition<TInput>(filter));
        }

        public static PipelineStageDefinition<TInput, TOutput> Project<TInput, TOutput>(
            Expression<Func<TInput, TOutput>> projection)
        {
            Ensure.IsNotNull(projection, nameof(projection));
            return PipelineStageDefinitionBuilder.Project(new ExpressionProjectionDefinition<TInput, TOutput>(projection));
        }

        public static PipelineStageDefinition<TInput, TOutput> ReplaceWith<TInput, TOutput>(
            Expression<Func<TInput, TOutput>> newRoot)
        {
            Ensure.IsNotNull(newRoot, nameof(newRoot));
            return PipelineStageDefinitionBuilder.ReplaceWith(new ExpressionAggregateExpressionDefinition<TInput, TOutput>(newRoot));
        }

        public static PipelineStageDefinition<TInput, TInput> Set<TInput, TFields>(
            Expression<Func<TInput, TFields>> fields)
        {
            var fieldsDefinition = new ExpressionSetFieldDefinitions<TInput, TFields>(fields);
            return PipelineStageDefinitionBuilder.Set(fieldsDefinition);
        }

        public static PipelineStageDefinition<TInput, BsonDocument> SetWindowFields<TInput, TWindowFields>(
            Expression<Func<ISetWindowFieldsPartition<TInput>, TWindowFields>> output)
        {
            Ensure.IsNotNull(output, nameof(output));
            return PipelineStageDefinitionBuilder.SetWindowFields(
                new ExpressionAggregateExpressionDefinition<ISetWindowFieldsPartition<TInput>, TWindowFields>(output));
        }

        public static PipelineStageDefinition<TInput, BsonDocument> SetWindowFields<TInput, TPartitionBy, TWindowFields>(
            Expression<Func<TInput, TPartitionBy>> partitionBy,
            SortDefinition<TInput> sortBy,
            Expression<Func<ISetWindowFieldsPartition<TInput>, TWindowFields>> output)
        {
            Ensure.IsNotNull(partitionBy, nameof(partitionBy));
            Ensure.IsNotNull(sortBy, nameof(sortBy));
            Ensure.IsNotNull(output, nameof(output));

            var contextData = new TranslationContextData().With("SortBy", sortBy);

            return PipelineStageDefinitionBuilder.SetWindowFields(
                new ExpressionAggregateExpressionDefinition<TInput, TPartitionBy>(partitionBy),
                sortBy,
                new ExpressionAggregateExpressionDefinition<ISetWindowFieldsPartition<TInput>, TWindowFields>(output, contextData));
        }
    }

    // from IAggregateFluentExtensions
    internal static class LinqAggregateFluentExtensions
    {
        public static IAggregateFluent<TNewResult> Bucket<TResult, TValue, TNewResult>(
            this IAggregateFluent<TResult> aggregate,
            Expression<Func<TResult, TValue>> groupBy,
            IEnumerable<TValue> boundaries,
            Expression<Func<IGrouping<TValue, TResult>, TNewResult>> output,
            AggregateBucketOptions<TValue> options = null)
        {
            Ensure.IsNotNull(aggregate, nameof(aggregate));
            return aggregate.AppendStage(LinqPipelineStages.Bucket(groupBy, boundaries, output, options));
        }

        public static IAggregateFluent<TNewResult> BucketAuto<TResult, TValue, TNewResult>(
            this IAggregateFluent<TResult> aggregate,
            Expression<Func<TResult, TValue>> groupBy,
            int buckets,
            Expression<Func<IGrouping<AggregateBucketAutoResultId<TValue>, TResult>, TNewResult>> output,
            AggregateBucketAutoOptions options = null)
        {
            Ensure.IsNotNull(aggregate, nameof(aggregate));
            return aggregate.AppendStage(LinqPipelineStages.BucketAuto(groupBy, buckets, output, options));
        }

        public static IAggregateFluent<TNewResult> Group<TResult, TKey, TNewResult>(this IAggregateFluent<TResult> aggregate, Expression<Func<TResult, TKey>> id, Expression<Func<IGrouping<TKey, TResult>, TNewResult>> group)
        {
            Ensure.IsNotNull(aggregate, nameof(aggregate));
            return aggregate.AppendStage(LinqPipelineStages.Group(id, group));
        }

        public static IAggregateFluent<TNewResult> Lookup<TResult, TForeignDocument, TNewResult>(
            this IAggregateFluent<TResult> aggregate,
            IMongoCollection<TForeignDocument> foreignCollection,
            Expression<Func<TResult, object>> localField,
            Expression<Func<TForeignDocument, object>> foreignField,
            Expression<Func<TNewResult, object>> @as,
            AggregateLookupOptions<TForeignDocument, TNewResult> options = null)
        {
            Ensure.IsNotNull(aggregate, nameof(aggregate));
            return aggregate.AppendStage(LinqPipelineStages.Lookup(foreignCollection, localField, foreignField, @as, options));
        }

        public static IAggregateFluent<TNewResult> Lookup<TResult, TForeignDocument, TAsElement, TAs, TNewResult>(
            this IAggregateFluent<TResult> aggregate,
            IMongoCollection<TForeignDocument> foreignCollection,
            BsonDocument let,
            PipelineDefinition<TForeignDocument, TAsElement> lookupPipeline,
            Expression<Func<TNewResult, TAs>> @as,
            AggregateLookupOptions<TForeignDocument, TNewResult> options = null)
            where TAs : IEnumerable<TAsElement>
        {
            Ensure.IsNotNull(aggregate, nameof(aggregate));
            return aggregate.AppendStage(LinqPipelineStages.Lookup<TResult, TForeignDocument, TAsElement, TAs, TNewResult>(
                foreignCollection,
                let,
                lookupPipeline,
                @as,
                options));
        }

        public static IAggregateFluent<TResult> Match<TResult>(this IAggregateFluent<TResult> aggregate, Expression<Func<TResult, bool>> filter)
        {
            Ensure.IsNotNull(aggregate, nameof(aggregate));
            return aggregate.AppendStage(LinqPipelineStages.Match(filter));
        }

        public static IAggregateFluent<TNewResult> Project<TResult, TNewResult>(this IAggregateFluent<TResult> aggregate, Expression<Func<TResult, TNewResult>> projection)
        {
            Ensure.IsNotNull(aggregate, nameof(aggregate));
            return aggregate.AppendStage(LinqPipelineStages.Project(projection));
        }

        public static IAggregateFluent<TResult> Set<TResult, TFields>(
            this IAggregateFluent<TResult> aggregate,
            Expression<Func<TResult, TFields>> fields)
        {
            Ensure.IsNotNull(aggregate, nameof(aggregate));
            return aggregate.AppendStage(LinqPipelineStages.Set(fields));
        }

        public static IAggregateFluent<BsonDocument> SetWindowFields<TResult, TWindowFields>(
            this IAggregateFluent<TResult> aggregate,
            Expression<Func<ISetWindowFieldsPartition<TResult>, TWindowFields>> output)
        {
            Ensure.IsNotNull(aggregate, nameof(aggregate));
            return aggregate.AppendStage(LinqPipelineStages.SetWindowFields(output));
        }

        public static IAggregateFluent<BsonDocument> SetWindowFields<TResult, TPartitionBy, TWindowFields>(
            this IAggregateFluent<TResult> aggregate,
            Expression<Func<TResult, TPartitionBy>> partitionBy,
            SortDefinition<TResult> sortBy,
            Expression<Func<ISetWindowFieldsPartition<TResult>, TWindowFields>> output)
        {
            Ensure.IsNotNull(aggregate, nameof(aggregate));
            return aggregate.AppendStage(LinqPipelineStages.SetWindowFields(partitionBy, sortBy, output));
        }

        public static IOrderedAggregateFluent<TResult> SortBy<TResult>(this IAggregateFluent<TResult> aggregate, Expression<Func<TResult, object>> field)
        {
            Ensure.IsNotNull(aggregate, nameof(aggregate));
            Ensure.IsNotNull(field, nameof(field));
            var sort = Builders<TResult>.Sort.Ascending(new ExpressionFieldDefinition<TResult>(field));
            return (IOrderedAggregateFluent<TResult>)aggregate.AppendStage(PipelineStageDefinitionBuilder.Sort(sort));
        }

        public static IOrderedAggregateFluent<TResult> SortByDescending<TResult>(this IAggregateFluent<TResult> aggregate, Expression<Func<TResult, object>> field)
        {
            Ensure.IsNotNull(aggregate, nameof(aggregate));
            Ensure.IsNotNull(field, nameof(field));
            var sort = Builders<TResult>.Sort.Descending(new ExpressionFieldDefinition<TResult>(field));
            return (IOrderedAggregateFluent<TResult>)aggregate.AppendStage(PipelineStageDefinitionBuilder.Sort(sort));
        }
    }

    // from IFindFluentExtensions
    internal static class LinqFindFluentExtensions
    {
        public static IFindFluent<TDocument, TNewProjection> Project<TDocument, TProjection, TNewProjection>(this IFindFluent<TDocument, TProjection> find, Expression<Func<TDocument, TNewProjection>> projection)
        {
            Ensure.IsNotNull(find, nameof(find));
            Ensure.IsNotNull(projection, nameof(projection));

            return find.Project<TNewProjection>(new FindExpressionProjectionDefinition<TDocument, TNewProjection>(projection));
        }

        public static IOrderedFindFluent<TDocument, TProjection> SortBy<TDocument, TProjection>(this IFindFluent<TDocument, TProjection> find, Expression<Func<TDocument, object>> field)
        {
            Ensure.IsNotNull(find, nameof(find));
            Ensure.IsNotNull(field, nameof(field));

            // We require an implementation of IFindFluent<TDocument, TProjection>
            // to also implement IOrderedFindFluent<TDocument, TProjection>
            return (IOrderedFindFluent<TDocument, TProjection>)find.Sort(
                new DirectionalSortDefinition<TDocument>(new ExpressionFieldDefinition<TDocument>(field), SortDirection.Ascending));
        }
    }

    // from PipelineDefinitionBuilder
    internal static class LinqPipelineDefinitionExtensions
    {
        public static PipelineDefinition<TInput, TOutput> Group<TInput, TIntermediate, TKey, TOutput>(
            this PipelineDefinition<TInput, TIntermediate> pipeline,
            Expression<Func<TIntermediate, TKey>> id,
            Expression<Func<IGrouping<TKey, TIntermediate>, TOutput>> group)
        {
            Ensure.IsNotNull(pipeline, nameof(pipeline));
            return pipeline.AppendStage(LinqPipelineStages.Group(id, group));
        }

        public static PipelineDefinition<TInput, TOutput> Match<TInput, TOutput>(
            this PipelineDefinition<TInput, TOutput> pipeline,
            Expression<Func<TOutput, bool>> filter)
        {
            Ensure.IsNotNull(pipeline, nameof(pipeline));
            return pipeline.AppendStage(LinqPipelineStages.Match(filter));
        }

        public static PipelineDefinition<TInput, TOutput> Project<TInput, TIntermediate, TOutput>(
            this PipelineDefinition<TInput, TIntermediate> pipeline,
            Expression<Func<TIntermediate, TOutput>> projection)
        {
            Ensure.IsNotNull(pipeline, nameof(pipeline));
            return pipeline.AppendStage(LinqPipelineStages.Project(projection));
        }

        public static PipelineDefinition<TInput, TOutput> Set<TInput, TOutput, TFields>(
           this PipelineDefinition<TInput, TOutput> pipeline,
           Expression<Func<TOutput, TFields>> fields)
        {
            Ensure.IsNotNull(fields, nameof(fields));
            return pipeline.AppendStage(LinqPipelineStages.Set(fields));
        }
    }
}
