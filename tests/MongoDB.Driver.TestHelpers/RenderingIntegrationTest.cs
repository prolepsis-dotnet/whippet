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
using FluentAssertions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Whippet.Core.TestHelpers.XunitExtensions;
using Xunit.Abstractions;

namespace MongoDB.Whippet.Tests
{
    public abstract class RenderingIntegrationTest<TFixture> : IntegrationTest<TFixture>
        where TFixture : MongoDatabaseFixture
    {
        public RenderingIntegrationTest(TFixture fixture, Action<RequireServer> requireServerCheck = null)
            : base(fixture, requireServerCheck)
        {
        }

        protected void AssertStages(IEnumerable<BsonDocument> stages, params string[] expectedStages)
        {
            AssertStages(stages, (IEnumerable<string>)expectedStages);
        }

        protected void AssertStages(IEnumerable<BsonDocument> stages, IEnumerable<string> expectedStages)
        {
            stages.Should().Equal(expectedStages.Where(s => s != null).Select(json => BsonDocument.Parse(json)));
        }

        protected static List<BsonDocument> Translate<TDocument, TResult>(IMongoCollection<TDocument> collection, IAggregateFluent<TResult> aggregate) =>
            Translate(collection, aggregate, out _);

        protected static List<BsonDocument> Translate<TDocument, TResult>(IMongoCollection<TDocument> collection, IAggregateFluent<TResult> aggregate, out IBsonSerializer<TResult> outputSerializer)
        {
            var pipelineDefinition = ((AggregateFluent<TDocument, TResult>)aggregate).Pipeline;
            var documentSerializer = collection.DocumentSerializer;
            return Translate(pipelineDefinition, documentSerializer, out outputSerializer);
        }

        protected static List<BsonDocument> Translate<TResult>(IMongoDatabase database, IAggregateFluent<TResult> aggregate)
        {
            var pipelineDefinition = ((AggregateFluent<NoPipelineInput, TResult>)aggregate).Pipeline;
            return Translate(pipelineDefinition, NoPipelineInputSerializer.Instance);
        }

        protected static List<BsonDocument> Translate<TDocument, TResult>(
            IMongoCollection<TDocument> collection,
            PipelineDefinition<TDocument, TResult> pipelineDefinition) =>
            Translate(pipelineDefinition, collection.DocumentSerializer, out _);

        protected static List<BsonDocument> Translate<TDocument, TResult>(
            PipelineDefinition<TDocument, TResult> pipelineDefinition,
            IBsonSerializer<TDocument> documentSerializer) =>
                Translate(pipelineDefinition, documentSerializer, out _);

        protected static List<BsonDocument> Translate<TDocument, TResult>(
            PipelineDefinition<TDocument, TResult> pipelineDefinition,
            IBsonSerializer<TDocument> documentSerializer,
            out IBsonSerializer<TResult> outputSerializer)
        {
            var serializerRegistry = BsonSerializer.SerializerRegistry;
            documentSerializer ??= serializerRegistry.GetSerializer<TDocument>();
            var renderedPipeline = pipelineDefinition.Render(new(documentSerializer, serializerRegistry));
            outputSerializer = renderedPipeline.OutputSerializer;
            return renderedPipeline.Documents.ToList();
        }

        protected BsonDocument Translate<TDocument>(IMongoCollection<TDocument> collection, FilterDefinition<TDocument> filterDefinition)
        {
            var documentSerializer = collection.DocumentSerializer;
            var serializerRegistry = BsonSerializer.SerializerRegistry;
            return filterDefinition.Render(new(documentSerializer, serializerRegistry));
        }

        protected BsonDocument TranslateFilter<TDocument>(IMongoCollection<TDocument> collection, FilterDefinition<TDocument> filter)
        {
            var documentSerializer = collection.DocumentSerializer;
            var serializerRegistry = BsonSerializer.SerializerRegistry;
            return filter.Render(new(documentSerializer, serializerRegistry));
        }

        protected BsonDocument TranslateFindFilter<TDocument, TProjection>(IMongoCollection<TDocument> collection, IFindFluent<TDocument, TProjection> find)
        {
            var filterDefinition = ((FindFluent<TDocument, TProjection>)find).Filter;
            return filterDefinition.Render(new(collection.DocumentSerializer, BsonSerializer.SerializerRegistry));
        }

        protected BsonDocument TranslateFindProjection<TDocument, TProjection>(
            IMongoCollection<TDocument> collection,
            IFindFluent<TDocument, TProjection> find) =>
                TranslateFindProjection(collection, find, out _);

        protected BsonDocument TranslateFindProjection<TDocument, TProjection>(
            IMongoCollection<TDocument> collection,
            IFindFluent<TDocument, TProjection> find,
            out IBsonSerializer<TProjection> projectionSerializer)
        {
            var projection = ((FindFluent<TDocument, TProjection>)find).Options.Projection;
            return TranslateFindProjection(collection, projection, out projectionSerializer);
        }

        protected BsonDocument TranslateFindProjection<TDocument, TProjection>(
            IMongoCollection<TDocument> collection,
            ProjectionDefinition<TDocument, TProjection> projection) =>
                TranslateFindProjection(collection, projection, out _);

        protected BsonDocument TranslateFindProjection<TDocument, TProjection>(
            IMongoCollection<TDocument> collection,
            ProjectionDefinition<TDocument, TProjection> projection,
            out IBsonSerializer<TProjection> projectionSerializer)
        {
            var documentSerializer = collection.DocumentSerializer;
            var serializerRegistry = BsonSerializer.SerializerRegistry;
            var renderedProjection = projection.Render(new(documentSerializer, serializerRegistry, renderForFind: true));
            projectionSerializer = renderedProjection.ProjectionSerializer;
            return renderedProjection.Document;
        }
    }
}
