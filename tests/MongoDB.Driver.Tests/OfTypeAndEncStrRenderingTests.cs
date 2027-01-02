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
using FluentAssertions;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Bson.Serialization.Serializers;
using Xunit;

namespace MongoDB.Whippet.Tests
{
    // Records the exact output of the filters and the stage that are not expression based but used to be rendered by the LINQ provider.
    public class OfTypeAndEncStrRenderingTests
    {
        private static readonly BsonDocument __operatorLikeDiscriminator = new("$gt", "");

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

        [Fact]
        public void OfType_with_scalar_convention_should_render_expected_result()
        {
            AssertOfType(Scalar("D"), "{ _t : 'D' }", "{ 'F._t' : 'D' }");
            AssertOfType(Scalar(1), "{ _t : 1 }", "{ 'F._t' : 1 }");
            AssertOfType(Scalar(BsonNull.Value), "{ _t : null }", "{ 'F._t' : null }");
            AssertOfType(Scalar("D", "E"), "{ _t : { $in : ['D', 'E'] } }", "{ 'F._t' : { $in : ['D', 'E'] } }");
            AssertOfType(Scalar(), "{ _t : { $in : [] } }", "{ 'F._t' : { $in : [] } }");
        }

        [Fact]
        public void OfType_with_hierarchical_convention_should_render_expected_result()
        {
            AssertOfType(Hierarchical("D"), "{ _t : 'D' }", "{ 'F._t' : 'D' }");
            AssertOfType(Hierarchical(new BsonArray { "B", "D" }), "{ _t : 'D' }", "{ 'F._t' : 'D' }");
        }

        [Fact]
        public void OfType_should_keep_explicit_eq_when_the_server_would_not_read_the_discriminator_as_a_value()
        {
            var regex = new BsonRegularExpression("^D", "i");

            AssertOfType(Scalar(__operatorLikeDiscriminator), "{ _t : { $eq : { $gt : '' } } }", "{ 'F._t' : { $eq : { $gt : '' } } }");
            AssertOfType(Hierarchical(__operatorLikeDiscriminator), "{ _t : { $eq : { $gt : '' } } }", "{ 'F._t' : { $eq : { $gt : '' } } }");
            AssertOfType(Scalar(regex), "{ _t : { $eq : /^D/i } }", "{ 'F._t' : { $eq : /^D/i } }");
            AssertOfType(Hierarchical(regex), "{ _t : { $eq : /^D/i } }", "{ 'F._t' : { $eq : /^D/i } }");
            AssertOfType(Scalar(new BsonDocument()), "{ _t : { } }", "{ 'F._t' : { } }");
            AssertOfType(Scalar(new BsonDocument("x", "$y")), "{ _t : { x : '$y' } }", "{ 'F._t' : { x : '$y' } }");
        }

        [Fact]
        public void OfType_with_same_type_should_match_everything()
        {
            AssertFilter(Builders<B>.Filter.OfType<B>(), "{ }", new ConventionSerializer<B>(Scalar("B")));
            PipelineStageDefinitionBuilder.OfType<B, B>().Render(CreateArgs(new ConventionSerializer<B>(Scalar("B")))).Document.Should().Be("{ $match : { } }");
        }

        [Fact]
        public void OfType_should_be_combined_with_derived_filter()
        {
            var derivedFilter = new BsonDocumentFilterDefinition<D>(new BsonDocument("X", 1));

            AssertFilter(Builders<B>.Filter.OfType(derivedFilter), "{ _t : 'D', X : 1 }", new ConventionSerializer<B>(Scalar("D")));
            AssertFilter(
                Builders<C>.Filter.OfType(new TestField(Scalar("D")), derivedFilter),
                "{ 'F._t' : 'D', 'F.X' : 1 }",
                BsonSerializer.LookupSerializer<C>());
        }

        [Fact]
        public void OfType_with_hierarchical_convention_and_no_discriminator_should_throw()
        {
            AssertOfTypeThrows(
                Hierarchical(null),
                "Discriminator value for type D is null which is not allowed with hierarchical discriminator conventions.");
        }

        [Fact]
        public void OfType_with_unknown_convention_should_throw()
        {
            AssertOfTypeThrows(new UnknownConvention(), "OfType is not supported with the configured discriminator convention.");
        }

        private static void AssertFilter(FilterDefinition<BsonDocument> filter, string expected)
            => AssertFilter(filter, expected, BsonDocumentSerializer.Instance);

        private static void AssertFilter<T>(FilterDefinition<T> filter, string expected, IBsonSerializer<T> serializer)
            => filter.Render(CreateArgs(serializer)).Should().Be(expected);

        private static void AssertOfType(IDiscriminatorConvention convention, string expectedForDocument, string expectedForField)
        {
            var serializer = new ConventionSerializer<B>(convention);

            AssertFilter(Builders<B>.Filter.OfType<D>(), expectedForDocument, serializer);
            AssertFilter(Builders<C>.Filter.OfType<B, D>(new TestField(convention)), expectedForField, BsonSerializer.LookupSerializer<C>());
            PipelineStageDefinitionBuilder.OfType<B, D>().Render(CreateArgs(serializer)).Document.Should().Be(new BsonDocument("$match", BsonDocument.Parse(expectedForDocument)));
        }

        private static void AssertOfTypeThrows(IDiscriminatorConvention convention, string expectedMessage)
        {
            var serializer = new ConventionSerializer<B>(convention);
            var exceptions = new[]
            {
                Record.Exception(() => Builders<B>.Filter.OfType<D>().Render(CreateArgs(serializer))),
                Record.Exception(() => Builders<C>.Filter.OfType<B, D>(new TestField(convention)).Render(CreateArgs(BsonSerializer.LookupSerializer<C>()))),
                Record.Exception(() => PipelineStageDefinitionBuilder.OfType<B, D>().Render(CreateArgs(serializer)))
            };

            foreach (var exception in exceptions)
            {
                exception.Should().BeOfType<NotSupportedException>().Which.Message.Should().Be(expectedMessage);
            }
        }

        private static RenderArgs<T> CreateArgs<T>(IBsonSerializer<T> serializer) => new(serializer, BsonSerializer.SerializerRegistry);

        private static IDiscriminatorConvention Hierarchical(BsonValue discriminator) => new HierarchicalConvention(discriminator);

        private static IDiscriminatorConvention Scalar(params BsonValue[] discriminators) => new ScalarConvention(discriminators);

        private class B
        {
        }

        private class C
        {
            public B F { get; set; }
        }

        private class D : B
        {
            public int X { get; set; }
        }

        private sealed class ConventionSerializer<T> : SerializerBase<T>, IHasDiscriminatorConvention
        {
            public ConventionSerializer(IDiscriminatorConvention convention) => DiscriminatorConvention = convention;

            public IDiscriminatorConvention DiscriminatorConvention { get; }
        }

        private sealed class TestField : FieldDefinition<C, B>
        {
            private readonly IDiscriminatorConvention _convention;

            public TestField(IDiscriminatorConvention convention) => _convention = convention;

            public override RenderedFieldDefinition<B> Render(RenderArgs<C> args)
            {
                var serializer = new ConventionSerializer<B>(_convention);
                return new RenderedFieldDefinition<B>("F", serializer, serializer, serializer);
            }
        }

        private class UnknownConvention : IDiscriminatorConvention
        {
            public string ElementName => "_t";

            public Type GetActualType(IBsonReader bsonReader, Type nominalType) => throw new NotImplementedException();

            public virtual BsonValue GetDiscriminator(Type nominalType, Type actualType) => throw new NotImplementedException();
        }

        private sealed class HierarchicalConvention : UnknownConvention, IHierarchicalDiscriminatorConvention
        {
            private readonly BsonValue _discriminator;

            public HierarchicalConvention(BsonValue discriminator) => _discriminator = discriminator;

            public override BsonValue GetDiscriminator(Type nominalType, Type actualType) => _discriminator;
        }

        private sealed class ScalarConvention : UnknownConvention, IScalarDiscriminatorConvention
        {
            private readonly BsonValue[] _discriminators;

            public ScalarConvention(BsonValue[] discriminators) => _discriminators = discriminators;

            public BsonValue[] GetDiscriminatorsForTypeAndSubTypes(Type type) => _discriminators;
        }
    }
}
