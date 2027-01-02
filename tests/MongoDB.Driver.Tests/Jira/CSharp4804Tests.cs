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

using System.Collections.Generic;
using System.Linq;
using FluentAssertions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Whippet.TestHelpers;
using Xunit;

namespace MongoDB.Whippet.Tests.Jira
{
    public class CSharp4804Tests : RenderingIntegrationTest<CSharp4804Tests.ClassFixture>
    {
        public CSharp4804Tests(ClassFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public void Find_Slice_with_field_name_and_limit_should_work()
        {
            var collection = Fixture.Collection;
            var projection = Builders<C>.Projection.Slice("A", 3);

            var translatedProjection = TranslateFindProjection<C, BsonDocument>(collection, projection);
            translatedProjection.Should().Be("{ A : { $slice : 3 } }");

            var options = new FindOptions { Projection = translatedProjection };
            var result = collection.FindSync(new BsonDocument(), BsonDocumentSerializer.Instance, options).Single();
            result["A"].AsBsonArray.Select(i => i.AsInt32).Should().Equal(1, 2, 3);
        }

        [Fact]
        public void Find_Slice_with_field_name_and_skip_and_limit_should_work()
        {
            var collection = Fixture.Collection;
            var projection = Builders<C>.Projection.Slice("A", 1, 3);

            var translatedProjection = TranslateFindProjection<C, BsonDocument>(collection, projection);
            translatedProjection.Should().Be("{ A : { $slice : [1, 3] } }");

            var options = new FindOptions { Projection = translatedProjection };
            var result = collection.FindSync(new BsonDocument(), BsonDocumentSerializer.Instance, options).Single();
            result["A"].AsBsonArray.Select(i => i.AsInt32).Should().Equal(2, 3, 4);
        }

        [Fact]
        public void Aggregate_Slice_with_field_name_and_limit_should_work()
        {
            var collection = Fixture.Collection;
            var projection = Builders<C>.Projection.Slice("A", 3);

            var renderedProjection = projection.Render(new(collection.DocumentSerializer, BsonSerializer.SerializerRegistry));
            renderedProjection.Should().Be("{ A : { $slice : ['$A', 3] } }");

            var stages = new[] { new BsonDocument("$project", renderedProjection) };
            var result = collection.Aggregate<BsonDocument>(stages).Single();
            result["A"].AsBsonArray.Select(i => i.AsInt32).Should().Equal(1, 2, 3);
        }

        [Fact]
        public void AggregateSlice_with_field_name_and_skip_and_limit_should_work()
        {
            var collection = Fixture.Collection;
            var projection = Builders<C>.Projection.Slice("A", 1, 3);

            var renderedProjection = projection.Render(new(collection.DocumentSerializer, BsonSerializer.SerializerRegistry));
            renderedProjection.Should().Be("{ A : { $slice : ['$A', 1, 3] } }");

            var stages = new[] { new BsonDocument("$project", renderedProjection) };
            var result = collection.Aggregate<BsonDocument>(stages).Single();
            result["A"].AsBsonArray.Select(i => i.AsInt32).Should().Equal(2, 3, 4);
        }

        public class C
        {
            public int Id { get; set; }
            public int[] A { get; set; }
        }

        public sealed class ClassFixture : MongoCollectionFixture<C>
        {
            protected override IEnumerable<C> InitialData =>
            [
                new C { Id = 1, A = new[] { 1, 2, 3, 4, 5 } }
            ];
        }
    }
}
