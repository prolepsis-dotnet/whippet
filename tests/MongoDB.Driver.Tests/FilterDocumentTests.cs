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
using System.Threading.Tasks;
using FluentAssertions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.TestHelpers.XunitExtensions;
using MongoDB.Whippet.GeoJsonObjectModel;
using Xunit;

namespace MongoDB.Whippet.Tests
{
    [Trait("Category", "Integration")]
    public class FilterDocumentTests
    {
        [Theory]
        [ParameterAttributeData]
        public async Task Distinct_should_return_the_stored_values(
            [Values(false, true)] bool usingSession,
            [Values(false, true)] bool async)
        {
            var collection = CreateCollection();
            using var session = usingSession ? collection.Database.Client.StartSession() : null;
            var filter = new BsonDocument("_id", new BsonDocument("$lt", 3));

            (await Distinct("color")).Should().BeEquivalentTo(new BsonValue[] { "Red", "Blue" });
            (await Distinct("tags")).Should().BeEquivalentTo(new BsonValue[] { 1, 2, 3 }); // the items, not the arrays
            (await Distinct("_id")).Should().BeEquivalentTo(new BsonValue[] { 1, 2 });
            (await Distinct("Color")).Should().BeEmpty(); // the name of the property, not of the field

            async Task<BsonValue[]> Distinct(string field)
            {
                using var cursor = (usingSession, async) switch
                {
                    (false, false) => collection.Distinct(field, filter),
                    (false, true) => await collection.DistinctAsync(field, filter),
                    (true, false) => collection.Distinct(session, field, filter),
                    (true, true) => await collection.DistinctAsync(session, field, filter)
                };
                return cursor.ToList().ToArray();
            }
        }

        [Fact]
        public void Find_should_accept_a_geometry_as_a_document()
        {
            var collection = CreateCollection();
            var square = GeoJson.Polygon(GeoJson.Position(0, 0), GeoJson.Position(0, 2), GeoJson.Position(2, 2), GeoJson.Position(2, 0), GeoJson.Position(0, 0));

            var result = collection.Find(new BsonDocument("location", new BsonDocument("$geoWithin", new BsonDocument("$geometry", square.ToBsonDocument())))).ToList();

            result.Select(c => c.Id).Should().Equal(1);
        }

        private static IMongoCollection<C> CreateCollection()
        {
            var database = DriverTestConfiguration.Client.GetDatabase(DriverTestConfiguration.DatabaseNamespace.DatabaseName);
            database.DropCollection(nameof(FilterDocumentTests));
            var collection = database.GetCollection<C>(nameof(FilterDocumentTests));
            collection.InsertMany(
            [
                new C { Id = 1, Color = Color.Red, Tags = [1, 2], Location = GeoJson.Point(GeoJson.Position(1, 1)) },
                new C { Id = 2, Color = Color.Blue, Tags = [2, 3], Location = GeoJson.Point(GeoJson.Position(5, 5)) },
                new C { Id = 3, Color = Color.Green, Tags = [4], Location = GeoJson.Point(GeoJson.Position(6, 6)) }
            ]);
            return collection;
        }

        public enum Color { Red, Blue, Green }

        public class C
        {
            public int Id { get; set; }

            [BsonElement("color")]
            [BsonRepresentation(BsonType.String)]
            public Color Color { get; set; }

            [BsonElement("tags")]
            public int[] Tags { get; set; }

            [BsonElement("location")]
            public GeoJsonPoint<GeoJson2DCoordinates> Location { get; set; }
        }
    }
}
