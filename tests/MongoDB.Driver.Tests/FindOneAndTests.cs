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
using System.Linq;
using System.Threading.Tasks;
using FluentAssertions;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.TestHelpers.XunitExtensions;
using Xunit;

namespace MongoDB.Whippet.Tests
{
    public class FindOneAndTests
    {
        public enum Method { Delete, Replace, Update }

        [Theory]
        [ParameterAttributeData]
        [Trait("Category", "Integration")]
        public async Task FindOneAnd_should_use_sort_projection_and_result_serializer(
            [Values(Method.Delete, Method.Replace, Method.Update)] Method method,
            [Values(false, true)] bool usingSession,
            [Values(false, true)] bool async)
        {
            var collection = CreateCollection();
            using var session = usingSession ? collection.Database.Client.StartSession() : null;
            var filter = new BsonDocument("X", new BsonDocument("$gt", 1));

            // without the sort the server would take document 2
            var result = await Execute(collection, session, method, filter, new NameSerializer(), new BsonDocument("X", -1), new BsonDocument { { "_id", 0 }, { "Name", 1 } }, async);

            result.Should().Be("Name: c"); // the serializer refuses every other field, so the projection was sent
            var changed = collection.Database.GetCollection<BsonDocument>(collection.CollectionNamespace.CollectionName).FindSync(new BsonDocument("_id", 3)).ToList();
            changed.Select(d => d["X"].AsInt32).Should().Equal(method == Method.Delete ? [] : [30]);
        }

        [Theory]
        [ParameterAttributeData]
        [Trait("Category", "Integration")]
        public async Task FindOneAnd_should_return_null_when_nothing_matches(
            [Values(Method.Delete, Method.Replace, Method.Update)] Method method,
            [Values(false, true)] bool async)
        {
            var collection = CreateCollection();

            var result = await Execute(collection, null, method, new BsonDocument("X", 99), new NameSerializer(), null, null, async);

            result.Should().BeNull();
        }

        [Theory]
        [ParameterAttributeData]
        [Trait("Category", "Integration")]
        public void FindOneAnd_without_result_serializer_should_return_the_document(
            [Values(Method.Delete, Method.Replace, Method.Update)] Method method)
        {
            var collection = CreateCollection();
            var filter = new BsonDocument("_id", 2);

            var result = method switch
            {
                Method.Delete => collection.FindOneAndDelete(filter),
                Method.Replace => collection.FindOneAndReplace(filter, new C { Id = 2, X = 20, Name = "r" }, new() { ReturnDocument = ReturnDocument.After }),
                _ => collection.FindOneAndUpdate(filter, new BsonDocument("$set", new BsonDocument("X", 20)), new() { ReturnDocument = ReturnDocument.After })
            };

            result.Id.Should().Be(2);
            result.X.Should().Be(method == Method.Delete ? 2 : 20);
            result.Name.Should().Be(method == Method.Replace ? "r" : "b");
        }

        [Theory]
        [ParameterAttributeData]
        public async Task FindOneAnd_should_throw_when_resultSerializer_is_null(
            [Values(Method.Delete, Method.Replace, Method.Update)] Method method,
            [Values(false, true)] bool async)
        {
            var collection = GetCollection();

            var exception = await Record.ExceptionAsync(() => Execute(collection, null, method, new BsonDocument(), null, null, null, async));

            exception.Should().BeOfType<ArgumentNullException>().Subject.ParamName.Should().Be("resultSerializer");
        }

        private static async Task<string> Execute(IMongoCollection<C> collection, IClientSessionHandle session, Method method, BsonDocument filter, IBsonSerializer<string> serializer, BsonDocument sort, BsonDocument projection, bool async)
        {
            var replacement = new C { Id = 3, X = 30, Name = "new" };
            var update = new BsonDocument("$set", new BsonDocument { { "X", 30 }, { "Name", "new" } });
            switch (method)
            {
                case Method.Delete:
                    var deleteOptions = new FindOneAndDeleteOptions { Sort = sort, Projection = projection };
                    return (session == null, async) switch
                    {
                        (true, false) => collection.FindOneAndDelete(filter, serializer, deleteOptions),
                        (true, true) => await collection.FindOneAndDeleteAsync(filter, serializer, deleteOptions),
                        (false, false) => collection.FindOneAndDelete(session, filter, serializer, deleteOptions),
                        (false, true) => await collection.FindOneAndDeleteAsync(session, filter, serializer, deleteOptions)
                    };
                case Method.Replace:
                    var replaceOptions = new FindOneAndReplaceOptions { Sort = sort, Projection = projection };
                    return (session == null, async) switch
                    {
                        (true, false) => collection.FindOneAndReplace(filter, replacement, serializer, replaceOptions),
                        (true, true) => await collection.FindOneAndReplaceAsync(filter, replacement, serializer, replaceOptions),
                        (false, false) => collection.FindOneAndReplace(session, filter, replacement, serializer, replaceOptions),
                        (false, true) => await collection.FindOneAndReplaceAsync(session, filter, replacement, serializer, replaceOptions)
                    };
                default:
                    var updateOptions = new FindOneAndUpdateOptions { Sort = sort, Projection = projection };
                    return (session == null, async) switch
                    {
                        (true, false) => collection.FindOneAndUpdate(filter, update, serializer, updateOptions),
                        (true, true) => await collection.FindOneAndUpdateAsync(filter, update, serializer, updateOptions),
                        (false, false) => collection.FindOneAndUpdate(session, filter, update, serializer, updateOptions),
                        (false, true) => await collection.FindOneAndUpdateAsync(session, filter, update, serializer, updateOptions)
                    };
            }
        }

        private static IMongoCollection<C> GetCollection() =>
            DriverTestConfiguration.Client.GetDatabase(DriverTestConfiguration.DatabaseNamespace.DatabaseName).GetCollection<C>(nameof(FindOneAndTests));

        private static IMongoCollection<C> CreateCollection()
        {
            var collection = GetCollection();
            collection.Database.DropCollection(nameof(FindOneAndTests));
            collection.InsertMany([new C { Id = 1, X = 1, Name = "a" }, new C { Id = 2, X = 2, Name = "b" }, new C { Id = 3, X = 3, Name = "c" }]);
            return collection;
        }

        public class C
        {
            public int Id { get; set; }
            public int X { get; set; }
            public string Name { get; set; }
        }

        // reads a document that has only a Name
        private sealed class NameSerializer : SerializerBase<string>
        {
            public override string Deserialize(BsonDeserializationContext context, BsonDeserializationArgs args)
            {
                context.Reader.ReadStartDocument();
                var result = $"{context.Reader.ReadName()}: {context.Reader.ReadString()}";
                context.Reader.ReadEndDocument();
                return result;
            }
        }
    }
}
