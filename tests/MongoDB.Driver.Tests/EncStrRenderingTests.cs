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

using FluentAssertions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using Xunit;

namespace MongoDB.Whippet.Tests
{
    // Records the exact output of the filters that are not expression based but used to be rendered by the LINQ provider.
    public class EncStrRenderingTests
    {
        [Theory]
        [InlineData("text", "'text'")]
        [InlineData("", "''")]
        [InlineData("a$b", "'a$b'")]
        [InlineData("a.b", "'a.b'")]
        [InlineData("$", "{ $literal : '$' }")]
        [InlineData("$other", "{ $literal : '$other' }")]
        [InlineData("$$ROOT", "{ $literal : '$$ROOT' }")]
        public void EncStr_filters_should_render_the_value_as_a_literal_when_the_server_would_read_it_as_a_path(string value, string expectedValue)
        {
            var builder = Builders<BsonDocument>.Filter;

            AssertFilter(builder.EncStrContains("a.b", value), $"{{ $expr : {{ $encStrContains : {{ input : '$a.b', substring : {expectedValue} }} }} }}");
            AssertFilter(builder.EncStrEndsWith("a.b", value), $"{{ $expr : {{ $encStrEndsWith : {{ input : '$a.b', suffix : {expectedValue} }} }} }}");
            AssertFilter(builder.EncStrNormalizedEq("a.b", value), $"{{ $expr : {{ $encStrNormalizedEq : {{ input : '$a.b', string : {expectedValue} }} }} }}");
            AssertFilter(builder.EncStrStartsWith("a.b", value), $"{{ $expr : {{ $encStrStartsWith : {{ input : '$a.b', prefix : {expectedValue} }} }} }}");
        }

        private static void AssertFilter(FilterDefinition<BsonDocument> filter, string expected)
            => filter.Render(new(BsonDocumentSerializer.Instance, BsonSerializer.SerializerRegistry)).Should().Be(expected);
    }
}
