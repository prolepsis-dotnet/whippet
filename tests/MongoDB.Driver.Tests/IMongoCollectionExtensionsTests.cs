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
using System.Threading;
using FluentAssertions;
using MongoDB.Bson;
using MongoDB.Whippet.Tests.Linq.Linq3Implementation;
using MongoDB.TestHelpers.XunitExtensions;
using Moq;
using Xunit;

namespace MongoDB.Whippet.Tests
{
    public class IMongoCollectionExtensionsTests
    {
        [Theory]
        [ParameterAttributeData]
        public void Aggregate_should_return_expected_result(
            [Values(false, true)] bool usingSession)
        {
            var collection = CreateMockCollection().Object;
            var session = usingSession ? new Mock<IClientSessionHandle>().Object : null;
            var options = new AggregateOptions();

            IAggregateFluent<Person> result;
            if (usingSession)
            {
                result = collection.Aggregate(session, options);
            }
            else
            {
                result = collection.Aggregate(options);
            }

            var fluent = result.Should().BeOfType<CollectionAggregateFluent<Person, Person>>().Subject;
            fluent._collection().Should().BeSameAs(collection);
            fluent._options().Should().BeSameAs(options);
            fluent._pipeline().Should().BeOfType<EmptyPipelineDefinition<Person>>();
            fluent._session().Should().BeSameAs(session);
        }

        [Theory]
        [ParameterAttributeData]
        public void AsQueryable_should_return_expected_result(
            [Values(false, true)] bool withSession)
        {
            var collection = CreateMockCollection().Object;
            var session = withSession ? Mock.Of<IClientSessionHandle>() : null;
            var options = new AggregateOptions();

            IQueryable<Person> result;
            if (withSession)
            {
                result = collection.AsQueryable(session, options);
            }
            else
            {
                result = collection.AsQueryable(options);
            }

            var queryable = result.Should().BeOfType<MongoDB.Whippet.Linq.Linq3Implementation.MongoQuery<Person, Person>>().Subject;
            var provider = queryable.Provider.Should().BeOfType<MongoDB.Whippet.Linq.Linq3Implementation.MongoQueryProvider<Person>>().Subject;
            provider._collection().Should().BeSameAs(collection);
            provider._options().Should().BeSameAs(options);
            provider._session().Should().BeSameAs(session);
        }

        [Theory]
        [ParameterAttributeData]
        public void Find_should_return_expected_result(
            [Values(false, true)] bool usingSession)
        {
            var mockCollection = CreateMockCollection();
            var collection = mockCollection.Object;
            var session = usingSession ? new Mock<IClientSessionHandle>().Object : null;
            var filterDefinition = Builders<Person>.Filter.Eq("FirstName", "Jack");
            var options = new FindOptions
            {
                AllowDiskUse = true,
                AllowPartialResults = true,
                BatchSize = 123,
                Collation = new Collation("en-us"),
                Comment = "comment",
                CursorType = CursorType.Tailable,
                MaxAwaitTime = TimeSpan.FromSeconds(1),
                MaxTime = TimeSpan.FromSeconds(2),
                NoCursorTimeout = true,
#pragma warning disable 618
                OplogReplay = true
#pragma warning restore 618
            };

            FindFluent<Person, Person> fluent;
            if (usingSession)
            {
                var result = collection.Find(session, filterDefinition, options);
                fluent = result.Should().BeOfType<FindFluent<Person, Person>>().Subject;
                fluent._filter().Should().BeSameAs(filterDefinition);
            }
            else
            {
                var result = collection.Find(filterDefinition, options);
                fluent = result.Should().BeOfType<FindFluent<Person, Person>>().Subject;
                fluent._filter().Should().BeSameAs(filterDefinition);
            }

            fluent._collection().Should().BeSameAs(collection);
            fluent._session().Should().BeSameAs(session);

            var actualOptions = fluent._options();
            actualOptions.AllowDiskUse.Should().Be(options.AllowDiskUse);
            actualOptions.AllowPartialResults.Should().Be(options.AllowPartialResults);
            actualOptions.BatchSize.Should().Be(options.BatchSize);
            actualOptions.Collation.Should().Be(options.Collation);
            actualOptions.Comment.Should().Be(options.Comment);
            actualOptions.CursorType.Should().Be(options.CursorType);
            actualOptions.MaxAwaitTime.Should().Be(options.MaxAwaitTime);
            actualOptions.MaxTime.Should().Be(options.MaxTime);
            actualOptions.NoCursorTimeout.Should().Be(options.NoCursorTimeout);
#pragma warning disable 618
            actualOptions.OplogReplay.Should().Be(options.OplogReplay);
#pragma warning restore 618
        }

        [Theory]
        [ParameterAttributeData]
        public void FindSync_should_call_collection_FindSync_with_expected_arguments(
            [Values(false, true)] bool usingSession,
            [Values(false, true)] bool async)
        {
            var mockCollection = CreateMockCollection();
            var collection = mockCollection.Object;
            var session = new Mock<IClientSessionHandle>().Object;
            var filterDefinition = Builders<Person>.Filter.Eq("FirstName", "Jack");
            var options = new FindOptions<Person>(); // no projection
            using var cancellationTokenSource = new CancellationTokenSource();
            var cancellationToken = cancellationTokenSource.Token;

            if (usingSession)
            {
                if (async)
                {
                    IMongoCollectionExtensions.FindAsync(collection, session, filterDefinition, options, cancellationToken);
                    mockCollection.Verify(m => m.FindAsync(session, filterDefinition, options, cancellationToken), Times.Once);
                }
                else
                {
                    IMongoCollectionExtensions.FindSync(collection, session, filterDefinition, options, cancellationToken);
                    mockCollection.Verify(m => m.FindSync(session, filterDefinition, options, cancellationToken), Times.Once);
                }
            }
            else
            {
                if (async)
                {
                    IMongoCollectionExtensions.FindAsync(collection, filterDefinition, options, cancellationToken);
                    mockCollection.Verify(m => m.FindAsync(filterDefinition, options, cancellationToken), Times.Once);
                }
                else
                {
                    IMongoCollectionExtensions.FindSync(collection, filterDefinition, options, cancellationToken);
                    mockCollection.Verify(m => m.FindSync(filterDefinition, options, cancellationToken), Times.Once);
                }
            }
        }

        [Theory]
        [ParameterAttributeData]
        public void FindOneAndDelete_should_call_collection_with_expected_arguments(
            [Values(false, true)] bool usingSession,
            [Values(false, true)] bool async)
        {
            var mockCollection = CreateMockCollection();
            var collection = mockCollection.Object;
            var session = new Mock<IClientSessionHandle>().Object;
            var filterDefinition = Builders<Person>.Filter.Eq("LastName", "Jack");
            var options = new FindOneAndDeleteOptions<Person>();
            using var cancellationTokenSource = new CancellationTokenSource();
            var cancellationToken = cancellationTokenSource.Token;

            if (usingSession)
            {
                if (async)
                {
                    IMongoCollectionExtensions.FindOneAndDeleteAsync(collection, session, filterDefinition, options, cancellationToken);
                    mockCollection.Verify(m => m.FindOneAndDeleteAsync(session, filterDefinition, options, cancellationToken), Times.Once);
                }
                else
                {
                    IMongoCollectionExtensions.FindOneAndDelete(collection, session, filterDefinition, options, cancellationToken);
                    mockCollection.Verify(m => m.FindOneAndDelete(session, filterDefinition, options, cancellationToken), Times.Once);
                }
            }
            else
            {
                if (async)
                {
                    IMongoCollectionExtensions.FindOneAndDeleteAsync(collection, filterDefinition, options, cancellationToken);
                    mockCollection.Verify(m => m.FindOneAndDeleteAsync(filterDefinition, options, cancellationToken), Times.Once);
                }
                else
                {
                    IMongoCollectionExtensions.FindOneAndDelete(collection, filterDefinition, options, cancellationToken);
                    mockCollection.Verify(m => m.FindOneAndDelete(filterDefinition, options, cancellationToken), Times.Once);
                }
            }
        }

        [Theory]
        [ParameterAttributeData]
        public void FindOneAndReplace_should_call_collection_with_expected_arguments(
            [Values(false, true)] bool usingSession,
            [Values(false, true)] bool async)
        {
            var mockCollection = CreateMockCollection();
            var collection = mockCollection.Object;
            var session = new Mock<IClientSessionHandle>().Object;
            var filterDefinition = Builders<Person>.Filter.Eq("FirstName", "Jack");
            var replacement = new Person();
            var options = new FindOneAndReplaceOptions<Person>();
            using var cancellationTokenSource = new CancellationTokenSource();
            var cancellationToken = cancellationTokenSource.Token;

            if (usingSession)
            {
                if (async)
                {
                    IMongoCollectionExtensions.FindOneAndReplaceAsync(collection, session, filterDefinition, replacement, options, cancellationToken);
                    mockCollection.Verify(m => m.FindOneAndReplaceAsync(session, filterDefinition, replacement, options, cancellationToken), Times.Once);
                }
                else
                {
                    IMongoCollectionExtensions.FindOneAndReplace(collection, session, filterDefinition, replacement, options, cancellationToken);
                    mockCollection.Verify(m => m.FindOneAndReplace(session, filterDefinition, replacement, options, cancellationToken), Times.Once);
                }
            }
            else
            {
                if (async)
                {
                    IMongoCollectionExtensions.FindOneAndReplaceAsync(collection, filterDefinition, replacement, options, cancellationToken);
                    mockCollection.Verify(m => m.FindOneAndReplaceAsync(filterDefinition, replacement, options, cancellationToken), Times.Once);
                }
                else
                {
                    IMongoCollectionExtensions.FindOneAndReplace(collection, filterDefinition, replacement, options, cancellationToken);
                    mockCollection.Verify(m => m.FindOneAndReplace(filterDefinition, replacement, options, cancellationToken), Times.Once);
                }
            }
        }

        [Theory]
        [ParameterAttributeData]
        public void FindOneAndUpdate_should_call_collection_with_expected_arguments(
            [Values(false, true)] bool usingSession,
            [Values(false, true)] bool async)
        {
            var mockCollection = CreateMockCollection();
            var collection = mockCollection.Object;
            var session = new Mock<IClientSessionHandle>().Object;
            var filterDefinition = Builders<Person>.Filter.Eq("FirstName", "Jack");
            var update = Builders<Person>.Update.Set("FirstName", "John");
            var options = new FindOneAndUpdateOptions<Person>();
            using var cancellationTokenSource = new CancellationTokenSource();
            var cancellationToken = cancellationTokenSource.Token;

            if (usingSession)
            {
                if (async)
                {
                    IMongoCollectionExtensions.FindOneAndUpdateAsync(collection, session, filterDefinition, update, options, cancellationToken);
                    mockCollection.Verify(m => m.FindOneAndUpdateAsync(session, filterDefinition, update, options, cancellationToken), Times.Once);
                }
                else
                {
                    IMongoCollectionExtensions.FindOneAndUpdate(collection, session, filterDefinition, update, options, cancellationToken);
                    mockCollection.Verify(m => m.FindOneAndUpdate(session, filterDefinition, update, options, cancellationToken), Times.Once);
                }
            }
            else
            {
                if (async)
                {
                    IMongoCollectionExtensions.FindOneAndUpdateAsync(collection, filterDefinition, update, options, cancellationToken);
                    mockCollection.Verify(m => m.FindOneAndUpdateAsync(filterDefinition, update, options, cancellationToken), Times.Once);
                }
                else
                {
                    IMongoCollectionExtensions.FindOneAndUpdate(collection, filterDefinition, update, options, cancellationToken);
                    mockCollection.Verify(m => m.FindOneAndUpdate(filterDefinition, update, options, cancellationToken), Times.Once);
                }
            }
        }

        [Theory]
        [ParameterAttributeData]
        public void Watch_should_call_collection_with_expected_arguments(
            [Values(false, true)] bool usingSession,
            [Values(false, true)] bool async)
        {
            var mockCollection = CreateMockCollection();
            var collection = mockCollection.Object;
            var session = new Mock<IClientSessionHandle>().Object;
            var options = new ChangeStreamOptions();
            using var cancellationTokenSource = new CancellationTokenSource();
            var cancellationToken = cancellationTokenSource.Token;

            if (usingSession)
            {
                if (async)
                {
                    collection.WatchAsync(session, options, cancellationToken);
                    mockCollection.Verify(m => m.WatchAsync(session, It.IsAny<EmptyPipelineDefinition<ChangeStreamDocument<Person>>>(), options, cancellationToken), Times.Once);
                }
                else
                {
                    collection.Watch(session, options, cancellationToken);
                    mockCollection.Verify(m => m.Watch(session, It.IsAny<EmptyPipelineDefinition<ChangeStreamDocument<Person>>>(), options, cancellationToken), Times.Once);
                }
            }
            else
            {
                if (async)
                {
                    collection.WatchAsync(options, cancellationToken);
                    mockCollection.Verify(m => m.WatchAsync(It.IsAny<EmptyPipelineDefinition<ChangeStreamDocument<Person>>>(), options, cancellationToken), Times.Once);
                }
                else
                {
                    collection.Watch(options, cancellationToken);
                    mockCollection.Verify(m => m.Watch(It.IsAny<EmptyPipelineDefinition<ChangeStreamDocument<Person>>>(), options, cancellationToken), Times.Once);
                }
            }
        }

        private Mock<IMongoCollection<Person>> CreateMockCollection()
        {
            var mockClient = new Mock<IMongoClient>();
            var clientSettings = new MongoClientSettings();
            mockClient.SetupGet(c => c.Settings).Returns(clientSettings);

            var mockDatabase = new Mock<IMongoDatabase>();
            mockDatabase.SetupGet(d => d.Client).Returns(mockClient.Object);

            var mockCollection = new Mock<IMongoCollection<Person>> { DefaultValue = DefaultValue.Mock };
            mockCollection.SetupGet(c => c.Database).Returns(mockDatabase.Object);
            var collectionSettings = new MongoCollectionSettings();
            mockCollection.SetupGet(s => s.DocumentSerializer).Returns(collectionSettings.SerializerRegistry.GetSerializer<Person>());
            mockCollection.SetupGet(s => s.Settings).Returns(collectionSettings);

            return mockCollection;
        }

        public class Person
        {
            public string FirstName;
            public string LastName;
            public int Age;
            public IEnumerable<Pet> Pets { get; set; }
        }


        public class Pet
        {
            public string Type { get; set; }
            public string Name { get; set; }
        }
    }
}
