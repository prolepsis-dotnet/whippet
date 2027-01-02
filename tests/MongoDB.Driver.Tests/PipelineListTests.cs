/* Copyright 2016-present MongoDB Inc.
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
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.TestHelpers.XunitExtensions;
using Moq;
using Xunit;

namespace MongoDB.Whippet.Tests
{
    public class PipelineListTests
    {
        private static readonly BsonDocument[] __pipeline = [new("$match", new BsonDocument("x", 1))];

        [Theory]
        [ParameterAttributeData]
        public async Task Aggregate_extensions_should_return_documents(
            [Values(false, true)] bool useDatabase,
            [Values(false, true)] bool usingSession,
            [Values(false, true)] bool async)
        {
            var mockCollection = new Mock<IMongoCollection<C>>();
            var mockDatabase = new Mock<IMongoDatabase>();
            var collection = mockCollection.Object;
            var database = mockDatabase.Object;
            var session = new Mock<IClientSessionHandle>().Object;
            var options = new AggregateOptions();
            using var cancellationTokenSource = new CancellationTokenSource();
            var token = cancellationTokenSource.Token;
            var serializer = BsonDocumentSerializer.Instance;

            switch (useDatabase, usingSession, async)
            {
                case (false, false, false):
                    collection.Aggregate(__pipeline, options, token);
                    mockCollection.Verify(m => m.Aggregate(__pipeline, serializer, options, token), Times.Once);
                    break;
                case (false, false, true):
                    await collection.AggregateAsync(__pipeline, options, token);
                    mockCollection.Verify(m => m.AggregateAsync(__pipeline, serializer, options, token), Times.Once);
                    break;
                case (false, true, false):
                    collection.Aggregate(session, __pipeline, options, token);
                    mockCollection.Verify(m => m.Aggregate(session, __pipeline, serializer, options, token), Times.Once);
                    break;
                case (false, true, true):
                    await collection.AggregateAsync(session, __pipeline, options, token);
                    mockCollection.Verify(m => m.AggregateAsync(session, __pipeline, serializer, options, token), Times.Once);
                    break;
                case (true, false, false):
                    database.Aggregate(__pipeline, options, token);
                    mockDatabase.Verify(m => m.Aggregate(__pipeline, serializer, options, token), Times.Once);
                    break;
                case (true, false, true):
                    await database.AggregateAsync(__pipeline, options, token);
                    mockDatabase.Verify(m => m.AggregateAsync(__pipeline, serializer, options, token), Times.Once);
                    break;
                case (true, true, false):
                    database.Aggregate(session, __pipeline, options, token);
                    mockDatabase.Verify(m => m.Aggregate(session, __pipeline, serializer, options, token), Times.Once);
                    break;
                case (true, true, true):
                    await database.AggregateAsync(session, __pipeline, options, token);
                    mockDatabase.Verify(m => m.AggregateAsync(session, __pipeline, serializer, options, token), Times.Once);
                    break;
            }
        }

        [Theory]
        [ParameterAttributeData]
        public async Task Watch_extensions_should_pass_the_pipeline_and_the_change_stream_serializer(
            [Values(false, true)] bool usingSession,
            [Values(false, true)] bool async)
        {
            var mockClient = new Mock<IMongoClient>();
            var mockDatabase = new Mock<IMongoDatabase>();
            var mockCollection = new Mock<IMongoCollection<C>>();
            var documentSerializer = BsonSerializer.LookupSerializer<C>();
            mockCollection.SetupGet(m => m.DocumentSerializer).Returns(documentSerializer);
            var session = new Mock<IClientSessionHandle>().Object;
            var options = new ChangeStreamOptions();
            using var cancellationTokenSource = new CancellationTokenSource();
            var token = cancellationTokenSource.Token;
            var untyped = new ChangeStreamDocumentSerializer<BsonDocument>(BsonDocumentSerializer.Instance);
            var typed = new ChangeStreamDocumentSerializer<C>(documentSerializer);

            switch (usingSession, async)
            {
                case (false, false):
                    mockClient.Object.Watch(__pipeline, options, token);
                    mockDatabase.Object.Watch(__pipeline, options, token);
                    mockCollection.Object.Watch(__pipeline, options, token);
                    mockClient.Verify(m => m.Watch(__pipeline, untyped, options, token), Times.Once);
                    mockDatabase.Verify(m => m.Watch(__pipeline, untyped, options, token), Times.Once);
                    mockCollection.Verify(m => m.Watch(__pipeline, typed, options, token), Times.Once);
                    break;
                case (false, true):
                    await mockClient.Object.WatchAsync(__pipeline, options, token);
                    await mockDatabase.Object.WatchAsync(__pipeline, options, token);
                    await mockCollection.Object.WatchAsync(__pipeline, options, token);
                    mockClient.Verify(m => m.WatchAsync(__pipeline, untyped, options, token), Times.Once);
                    mockDatabase.Verify(m => m.WatchAsync(__pipeline, untyped, options, token), Times.Once);
                    mockCollection.Verify(m => m.WatchAsync(__pipeline, typed, options, token), Times.Once);
                    break;
                case (true, false):
                    mockClient.Object.Watch(session, __pipeline, options, token);
                    mockDatabase.Object.Watch(session, __pipeline, options, token);
                    mockCollection.Object.Watch(session, __pipeline, options, token);
                    mockClient.Verify(m => m.Watch(session, __pipeline, untyped, options, token), Times.Once);
                    mockDatabase.Verify(m => m.Watch(session, __pipeline, untyped, options, token), Times.Once);
                    mockCollection.Verify(m => m.Watch(session, __pipeline, typed, options, token), Times.Once);
                    break;
                case (true, true):
                    await mockClient.Object.WatchAsync(session, __pipeline, options, token);
                    await mockDatabase.Object.WatchAsync(session, __pipeline, options, token);
                    await mockCollection.Object.WatchAsync(session, __pipeline, options, token);
                    mockClient.Verify(m => m.WatchAsync(session, __pipeline, untyped, options, token), Times.Once);
                    mockDatabase.Verify(m => m.WatchAsync(session, __pipeline, untyped, options, token), Times.Once);
                    mockCollection.Verify(m => m.WatchAsync(session, __pipeline, typed, options, token), Times.Once);
                    break;
            }
        }

        [Theory]
        [ParameterAttributeData]
        [Trait("Category", "Integration")]
        public async Task Aggregate_should_give_the_result_serializer_the_reader_of_the_batch(
            [Values(false, true)] bool withOut,
            [Values(false, true)] bool usingSession,
            [Values(false, true)] bool async)
        {
            var collection = CreateCollection();
            var pipeline = new List<BsonDocument> { new("$match", new BsonDocument("x", new BsonDocument("$gt", 1))), new("$sort", new BsonDocument("x", 1)) };
            if (withOut)
            {
                pipeline.Add(new("$out", collection.CollectionNamespace.CollectionName + "_out"));
            }
            var serializer = new ReaderRecordingSerializer();
            using var session = usingSession ? collection.Database.Client.StartSession() : null;

            using var cursor = (usingSession, async) switch
            {
                (false, false) => collection.Aggregate(pipeline, serializer),
                (false, true) => await collection.AggregateAsync(pipeline, serializer),
                (true, false) => collection.Aggregate(session, pipeline, serializer),
                (true, true) => await collection.AggregateAsync(session, pipeline, serializer)
            };
            var results = async ? await cursor.ToListAsync() : cursor.ToList();

            results.Should().BeEquivalentTo([2, 3]);
            serializer.ReaderTypes.Should().Equal(typeof(BsonBinaryReader), typeof(BsonBinaryReader));
        }

        [Theory]
        [ParameterAttributeData]
        [Trait("Category", "Integration")]
        public async Task Aggregate_on_database_should_give_the_result_serializer_the_reader_of_the_batch(
            [Values(false, true)] bool async)
        {
            var admin = DriverTestConfiguration.Client.GetDatabase("admin");
            BsonDocument[] pipeline = [new("$currentOp", new BsonDocument()), new("$limit", 1), new("$project", new BsonDocument { { "_id", 0 }, { "x", new BsonDocument("$literal", 7) } })];
            var serializer = new ReaderRecordingSerializer();

            using var cursor = async ? await admin.AggregateAsync(pipeline, serializer) : admin.Aggregate(pipeline, serializer);

            cursor.ToList().Should().Equal(7);
            serializer.ReaderTypes.Should().Equal(typeof(BsonBinaryReader));
        }

        [Theory]
        [ParameterAttributeData]
        public async Task AggregateToCollection_should_throw_when_pipeline_does_not_end_with_an_output_stage(
            [Values("[]", "[{ $match : { } }]", "[{ $out : 'a' }, { $match : { } }]")] string json,
            [Values(false, true)] bool async)
        {
            var pipeline = BsonSerializer.Deserialize<BsonDocument[]>(json);
            var database = DriverTestConfiguration.Client.GetDatabase(DriverTestConfiguration.DatabaseNamespace.DatabaseName);
            var collection = database.GetCollection<BsonDocument>("unused");

            var exceptions = async
                ? new[] { await Record.ExceptionAsync(() => collection.AggregateToCollectionAsync(pipeline)), await Record.ExceptionAsync(() => database.AggregateToCollectionAsync(pipeline)) }
                : new[] { Record.Exception(() => collection.AggregateToCollection(pipeline)), Record.Exception(() => database.AggregateToCollection(pipeline)) };

            exceptions.Should().OnlyContain(e => e is InvalidOperationException && e.Message.EndsWith("requires that the last stage be $out or $merge."));
        }

        [Theory]
        [ParameterAttributeData]
        public async Task Methods_should_throw_when_resultSerializer_is_null(
            [Values(false, true)] bool async)
        {
            var client = DriverTestConfiguration.Client;
            var database = client.GetDatabase(DriverTestConfiguration.DatabaseNamespace.DatabaseName);
            var collection = database.GetCollection<C>("unused");
            IBsonSerializer<C> serializer = null;

            var exceptions = async
                ? new[]
                {
                    await Record.ExceptionAsync(() => collection.AggregateAsync(__pipeline, serializer)),
                    await Record.ExceptionAsync(() => database.AggregateAsync(__pipeline, serializer)),
                    await Record.ExceptionAsync(() => collection.WatchAsync(__pipeline, serializer)),
                    await Record.ExceptionAsync(() => database.WatchAsync(__pipeline, serializer)),
                    await Record.ExceptionAsync(() => client.WatchAsync(__pipeline, serializer))
                }
                : new[]
                {
                    Record.Exception(() => collection.Aggregate(__pipeline, serializer)),
                    Record.Exception(() => database.Aggregate(__pipeline, serializer)),
                    Record.Exception(() => collection.Watch(__pipeline, serializer)),
                    Record.Exception(() => database.Watch(__pipeline, serializer)),
                    Record.Exception(() => client.Watch(__pipeline, serializer))
                };

            exceptions.Select(e => (e as ArgumentNullException)?.ParamName).Should().Equal(Enumerable.Repeat("resultSerializer", 5));
        }

        private static IMongoCollection<BsonDocument> CreateCollection()
        {
            var database = DriverTestConfiguration.Client.GetDatabase(DriverTestConfiguration.DatabaseNamespace.DatabaseName);
            var collection = database.GetCollection<BsonDocument>(nameof(PipelineListTests));
            database.DropCollection(collection.CollectionNamespace.CollectionName);
            collection.InsertMany(Enumerable.Range(1, 3).Select(i => new BsonDocument { { "_id", i }, { "x", i } }));
            return collection;
        }

        public class C
        {
            public int Id { get; set; }
        }

        // Reads only the element x, and records what kind of reader it was given: a BsonDocumentReader would mean that a BsonDocument was made first.
        private sealed class ReaderRecordingSerializer : SerializerBase<int>
        {
            public List<Type> ReaderTypes { get; } = new();

            public override int Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
            {
                var reader = context.Reader;
                ReaderTypes.Add(reader.GetType());
                var result = 0;
                reader.ReadStartDocument();
                while (reader.ReadBsonType() != BsonType.EndOfDocument)
                {
                    if (reader.ReadName() == "x")
                    {
                        result = reader.ReadInt32();
                    }
                    else
                    {
                        reader.SkipValue();
                    }
                }
                reader.ReadEndDocument();
                return result;
            }
        }
    }
}
