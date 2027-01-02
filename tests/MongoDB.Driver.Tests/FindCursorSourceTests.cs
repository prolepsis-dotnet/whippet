/* Copyright 2013-present MongoDB Inc.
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
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Bson.TestHelpers;
using MongoDB.TestHelpers.XunitExtensions;
using MongoDB.Whippet.Core;
using MongoDB.Whippet.Core.Events;
using Moq;
using Xunit;

namespace MongoDB.Whippet.Tests
{
    public class FindCursorSourceTests
    {
        private static readonly FilterDefinition<Person> __filter = new BsonDocument("LastName", "Smith");

        [Theory]
        [ParameterAttributeData]
        public async Task Each_ToCursor_should_run_the_find_with_the_same_arguments(
            [Values(false, true)] bool usingSession,
            [Values(false, true)] bool async)
        {
            var collection = new RecordingCollection();
            var session = usingSession ? Mock.Of<IClientSessionHandle>() : null;
            using var cancellationTokenSource = new CancellationTokenSource();
            var options = new FindOptions { Limit = 7, Sort = new BsonDocument("LastName", 1) };
            var subject = Find(collection, session, options);

            collection.Calls.Should().BeEmpty();
            for (var i = 0; i < 2; i++)
            {
                _ = async ? await subject.ToCursorAsync(cancellationTokenSource.Token) : subject.ToCursor(cancellationTokenSource.Token);
            }

            collection.Calls.Should().HaveCount(2);
            foreach (var call in collection.Calls)
            {
                call.Async.Should().Be(async);
                call.Session.Should().BeSameAs(session);
                call.Filter.Should().BeSameAs(__filter);
                call.ResultSerializer.Should().BeSameAs(collection.Object.DocumentSerializer);
                call.Options.Limit.Should().Be(7);
                call.Options.Sort.Should().Be(options.Sort);
                call.CancellationToken.Should().Be(cancellationTokenSource.Token);
            }
        }

        [Fact]
        public void Find_should_not_see_later_changes_to_the_options()
        {
            var collection = new RecordingCollection();
            var options = new FindOptions { Limit = 7 };
            var subject = Find(collection, null, options);

            options.Limit = 8;
            subject.ToCursor();

            collection.Calls.Single().Options.Limit.Should().Be(7);
        }

        [Fact]
        public void Find_without_options_should_add_only_what_the_method_needs()
        {
            var collection = new RecordingCollection();
            var subject = Find(collection, null, null);

            subject.ToList();
            subject.Any();
            subject.First();
            subject.Single();

            collection.Calls.Select(c => c.Options?.Limit).Should().Equal(null, 1, 1, 2);
            collection.Calls.Select(c => c.Options?.Projection).Should().Equal(null, new BsonDocument("_id", 1), null, null);
        }

        [Theory]
        [ParameterAttributeData]
        public void Find_should_throw_when_collection_is_null([Values(false, true)] bool usingSession)
        {
            IMongoCollection<Person> collection = null;

            var exception = Record.Exception(() => usingSession ? collection.Find(Mock.Of<IClientSessionHandle>(), __filter) : collection.Find(__filter));

            exception.Should().BeOfType<ArgumentNullException>().Subject.ParamName.Should().Be("collection");
        }

        [Fact]
        public void Find_should_throw_when_filter_is_null()
        {
            var exception = Record.Exception(() => new RecordingCollection().Object.Find((FilterDefinition<Person>)null));

            exception.Should().BeOfType<ArgumentNullException>().Subject.ParamName.Should().Be("filter");
        }

        [Theory]
        [ParameterAttributeData]
        public async Task Any_should_ask_for_one_id(
            [Values(null, 0, 1, 7)] int? limit,
            [Values(false, true)] bool usingSession,
            [Values(false, true)] bool async)
        {
            var collection = new RecordingCollection();
            var session = usingSession ? Mock.Of<IClientSessionHandle>() : null;
            var options = new FindOptions { Limit = limit, Projection = new BsonDocument("LastName", 1), Skip = 3 };
            var subject = Find(collection, session, options);

            var result = async ? await subject.AnyAsync() : subject.Any();

            result.Should().BeTrue();
            var call = collection.Calls.Single();
            call.Async.Should().Be(async);
            call.Session.Should().BeSameAs(session);
            call.ResultSerializer.Should().BeSameAs(BsonDocumentSerializer.Instance);
            call.Options.Limit.Should().Be(1);
            call.Options.Projection.Should().Be("{ _id : 1 }");
            call.Options.Skip.Should().Be(3);
        }

        [Theory]
        [ParameterAttributeData]
        public async Task First_and_Single_should_limit_the_find_and_leave_the_source_unchanged(
            [Values("First", "FirstOrDefault", "Single", "SingleOrDefault")] string method,
            [Values(null, 0, 1, 2, 7)] int? limit,
            [Values(false, true)] bool usingSession,
            [Values(false, true)] bool async)
        {
            var collection = new RecordingCollection();
            var session = usingSession ? Mock.Of<IClientSessionHandle>() : null;
            var options = new FindOptions { Limit = limit, Projection = new BsonDocument("LastName", 1), Skip = 3 };
            var subject = Find(collection, session, options);

            var result = (method, async) switch
            {
                ("First", false) => subject.First(),
                ("First", true) => await subject.FirstAsync(),
                ("FirstOrDefault", false) => subject.FirstOrDefault(),
                ("FirstOrDefault", true) => await subject.FirstOrDefaultAsync(),
                ("Single", false) => subject.Single(),
                ("Single", true) => await subject.SingleAsync(),
                ("SingleOrDefault", false) => subject.SingleOrDefault(),
                _ => await subject.SingleOrDefaultAsync()
            };
            subject.ToList();

            result.LastName.Should().Be("Smith");
            var expectedLimit = method.StartsWith("First") ? 1 : limit is null or 7 ? 2 : limit;
            collection.Calls.Should().HaveCount(2);
            collection.Calls[0].Async.Should().Be(async);
            collection.Calls[0].Session.Should().BeSameAs(session);
            collection.Calls[0].Options.Limit.Should().Be(expectedLimit);
            collection.Calls[0].Options.Projection.Should().Be(options.Projection);
            collection.Calls[0].Options.Skip.Should().Be(3);
            collection.Calls[1].Options.Limit.Should().Be(limit);
        }

        [Theory]
        [Trait("Category", "Integration")]
        [InlineData("Any", 1, "{ _id : 1 }")]
        [InlineData("First", 1, null)]
        [InlineData("FirstOrDefault", 1, null)]
        [InlineData("Single", 2, null)]
        [InlineData("SingleOrDefault", 2, null)]
        [InlineData("ToList", null, null)]
        public void Command_should_have_the_expected_limit_and_projection(string method, int? expectedLimit, string expectedProjection)
        {
            var eventCapturer = new EventCapturer().Capture<CommandStartedEvent>(e => e.CommandName == "find");
            using var client = DriverTestConfiguration.CreateMongoClient(eventCapturer);
            var collection = client
                .GetDatabase(DriverTestConfiguration.DatabaseNamespace.DatabaseName)
                .GetCollection<BsonDocument>(nameof(FindCursorSourceTests));
            collection.DeleteMany(new BsonDocument());
            collection.InsertMany(Enumerable.Range(1, 3).Select(i => new BsonDocument { { "_id", i }, { "x", i } }));
            var single = method.StartsWith("Single");
            var subject = collection.Find(single ? new BsonDocument("_id", 1) : new BsonDocument(), new FindOptions { Sort = new BsonDocument("_id", 1) });

            switch (method)
            {
                case "Any": subject.Any().Should().BeTrue(); break;
                case "First": subject.First()["x"].Should().Be(1); break;
                case "FirstOrDefault": subject.FirstOrDefault()["x"].Should().Be(1); break;
                case "Single": subject.Single()["x"].Should().Be(1); break;
                case "SingleOrDefault": subject.SingleOrDefault()["x"].Should().Be(1); break;
                case "ToList": subject.ToList().Select(d => d["x"].AsInt32).Should().Equal(1, 2, 3); break;
            }

            var command = eventCapturer.Next().Should().BeOfType<CommandStartedEvent>().Subject.Command;
            command.GetValue("limit", null).Should().Be(expectedLimit == null ? null : (BsonValue)expectedLimit.Value);
            command.GetValue("projection", null).Should().Be(expectedProjection == null ? null : BsonDocument.Parse(expectedProjection));
            command["sort"].Should().Be(BsonDocument.Parse("{ _id : 1 }"));
            eventCapturer.Any().Should().BeFalse();
        }

        [Fact]
        [Trait("Category", "Integration")]
        public void Single_should_throw_when_there_is_more_than_one_document()
        {
            var collection = DriverTestConfiguration.Client
                .GetDatabase(DriverTestConfiguration.DatabaseNamespace.DatabaseName)
                .GetCollection<BsonDocument>(nameof(FindCursorSourceTests));
            collection.DeleteMany(new BsonDocument());
            collection.InsertMany(Enumerable.Range(1, 3).Select(i => new BsonDocument("_id", i)));

            var exception = Record.Exception(() => collection.Find(new BsonDocument()).Single());

            exception.Should().BeOfType<InvalidOperationException>();
        }

        // private methods
        private static IAsyncCursorSource<Person> Find(RecordingCollection collection, IClientSessionHandle session, FindOptions options) =>
            session == null ? collection.Object.Find(__filter, options) : collection.Object.Find(session, __filter, options);

        // nested types
        public class Person
        {
            public string LastName { get; set; }
        }

        private sealed class Call
        {
            public bool Async { get; set; }
            public IClientSessionHandle Session { get; set; }
            public FilterDefinition<Person> Filter { get; set; }
            public IBsonSerializer ResultSerializer { get; set; }
            public FindOptions Options { get; set; }
            public CancellationToken CancellationToken { get; set; }
        }

        private sealed class RecordingCollection
        {
            private readonly Mock<IMongoCollection<Person>> _mock = new();

            public RecordingCollection()
            {
                _mock.SetupGet(c => c.DocumentSerializer).Returns(BsonSerializer.SerializerRegistry.GetSerializer<Person>());
                SetUp(() => new Person { LastName = "Smith" });
                SetUp(() => new BsonDocument("_id", 1));
            }

            public List<Call> Calls { get; } = new();
            public IMongoCollection<Person> Object => _mock.Object;

            private void SetUp<TResult>(Func<TResult> createResult)
            {
                _mock
                    .Setup(c => c.FindSync(It.IsAny<FilterDefinition<Person>>(), It.IsAny<IBsonSerializer<TResult>>(), It.IsAny<FindOptions>(), It.IsAny<CancellationToken>()))
                    .Returns((FilterDefinition<Person> f, IBsonSerializer<TResult> r, FindOptions o, CancellationToken t) => Run(false, null, f, r, o, t));
                _mock
                    .Setup(c => c.FindSync(It.IsAny<IClientSessionHandle>(), It.IsAny<FilterDefinition<Person>>(), It.IsAny<IBsonSerializer<TResult>>(), It.IsAny<FindOptions>(), It.IsAny<CancellationToken>()))
                    .Returns((IClientSessionHandle s, FilterDefinition<Person> f, IBsonSerializer<TResult> r, FindOptions o, CancellationToken t) => Run(false, s, f, r, o, t));
                _mock
                    .Setup(c => c.FindAsync(It.IsAny<FilterDefinition<Person>>(), It.IsAny<IBsonSerializer<TResult>>(), It.IsAny<FindOptions>(), It.IsAny<CancellationToken>()))
                    .Returns((FilterDefinition<Person> f, IBsonSerializer<TResult> r, FindOptions o, CancellationToken t) => Task.FromResult(Run(true, null, f, r, o, t)));
                _mock
                    .Setup(c => c.FindAsync(It.IsAny<IClientSessionHandle>(), It.IsAny<FilterDefinition<Person>>(), It.IsAny<IBsonSerializer<TResult>>(), It.IsAny<FindOptions>(), It.IsAny<CancellationToken>()))
                    .Returns((IClientSessionHandle s, FilterDefinition<Person> f, IBsonSerializer<TResult> r, FindOptions o, CancellationToken t) => Task.FromResult(Run(true, s, f, r, o, t)));

                IAsyncCursor<TResult> Run(bool async, IClientSessionHandle session, FilterDefinition<Person> filter, IBsonSerializer<TResult> serializer, FindOptions options, CancellationToken cancellationToken)
                {
                    Calls.Add(new Call
                    {
                        Async = async,
                        Session = session,
                        Filter = filter,
                        ResultSerializer = serializer,
                        Options = options,
                        CancellationToken = cancellationToken
                    });
                    var cursor = new Mock<IAsyncCursor<TResult>>();
                    cursor.SetupSequence(c => c.MoveNext(It.IsAny<CancellationToken>())).Returns(true).Returns(false);
                    cursor.SetupSequence(c => c.MoveNextAsync(It.IsAny<CancellationToken>())).Returns(Task.FromResult(true)).Returns(Task.FromResult(false));
                    cursor.SetupGet(c => c.Current).Returns(new[] { createResult() });
                    return cursor.Object;
                }
            }
        }
    }
}
