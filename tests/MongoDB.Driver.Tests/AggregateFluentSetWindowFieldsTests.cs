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

using System.Linq;
using FluentAssertions;
using MongoDB.Bson;
using MongoDB.Whippet.Core.Misc;
using MongoDB.Whippet.Core.TestHelpers.XunitExtensions;
using Xunit;

namespace MongoDB.Whippet.Tests
{
    public class AggregateFluentSetWindowFieldsTests : RenderingIntegrationTest
    {
        [Fact]
        public void SetWindowFields_with_output_should_work()
        {
            RequireServer.Check().Supports(Feature.SetWindowFields);
            var collection = CreateCollection();

            var aggregate = collection.Aggregate()
                .SetWindowFields<BsonDocument>(output: BsonDocument.Parse("{ Total : { $sum : '$Quantity' } }"));

            var stages = Translate(collection, aggregate);
            AssertStages(stages, "{ $setWindowFields : { output : { Total : { $sum : '$Quantity' } } } }");

            var results = aggregate.ToList();
            results.OrderBy(r => r["_id"]).Select(r => r["Total"].AsInt32).Should().Equal(60, 60, 60);
        }

        [Fact]
        public void SetWindowFields_with_partitionBy_and_output_should_work()
        {
            RequireServer.Check().Supports(Feature.SetWindowFields);
            var collection = CreateCollection();

            var aggregate = collection.Aggregate()
                .SetWindowFields<string, BsonDocument>(
                    partitionBy: "$State",
                    output: BsonDocument.Parse("{ Total : { $sum : '$Quantity' } }"));

            var stages = Translate(collection, aggregate);
            AssertStages(stages, "{ $setWindowFields : { partitionBy : '$State', output : { Total : { $sum : '$Quantity' } } } }");

            var results = aggregate.ToList();
            results.OrderBy(r => r["_id"]).Select(r => r["Total"].AsInt32).Should().Equal(30, 30, 30);
        }

        [Fact]
        public void SetWindowFields_with_partitionBy_sortBy_and_output_should_work()
        {
            RequireServer.Check().Supports(Feature.SetWindowFields);
            var collection = CreateCollection();

            var aggregate = collection.Aggregate()
                .SetWindowFields<string, BsonDocument>(
                    partitionBy: "$State",
                    sortBy: Builders<CakeSale>.Sort.Descending("Year"),
                    output: BsonDocument.Parse("{ Total : { $sum : '$Quantity', window : { documents : ['unbounded', 'current'] } } }"));

            var stages = Translate(collection, aggregate);
            AssertStages(
                stages,
                "{ $setWindowFields : { partitionBy : '$State', sortBy : { Year : -1 }, output : { Total : { $sum : '$Quantity', window : { documents : ['unbounded', 'current'] } } } } }");

            var results = aggregate.ToList();
            results.OrderBy(r => r["_id"]).Select(r => r["Total"].AsInt32).Should().Equal(30, 20, 30);
        }

        private IMongoCollection<CakeSale> CreateCollection()
        {
            var collection = GetCollection<CakeSale>();
            CreateCollection(
                collection,
                new CakeSale { Id = 1, State = "CA", Year = 2019, Quantity = 10 },
                new CakeSale { Id = 2, State = "CA", Year = 2020, Quantity = 20 },
                new CakeSale { Id = 3, State = "WA", Year = 2019, Quantity = 30 });
            return collection;
        }

        public class CakeSale
        {
            public int Id { get; set; }
            public string State { get; set; }
            public int Year { get; set; }
            public int Quantity { get; set; }
        }
    }
}
