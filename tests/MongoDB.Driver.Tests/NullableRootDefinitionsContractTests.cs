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

// NullabilityInfoContext does not exist on net472, so these contract tests are compiled out there;
// net472 relies on the four-TFM library build (zero warnings) for annotation coverage.
#if NET6_0_OR_GREATER
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using FluentAssertions;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Attributes;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver.Core.Operations;
using MongoDB.Driver.GeoJsonObjectModel;
using MongoDB.Driver.Search;
using Xunit;

namespace MongoDB.Driver.Tests
{
    // Contract tests for the nullable rollout of the MongoDB.Driver root definitions and builders (Pass 1k):
    // annotations that encode a deliberate decision must be visible to consumers through reflection. These tests
    // never connect to a server and do not register anything in the global serializer registry (class-map
    // serializers are built directly; BsonClassMap.Freeze may register the object class map, which is harmless
    // and repeatable).
    public class NullableRootDefinitionsContractTests
    {
        private static readonly NullabilityInfoContext __context = new NullabilityInfoContext();

        private static NullabilityInfo Param(MethodBase method, int index) =>
            __context.Create(method.GetParameters()[index]);

        private static NullabilityInfo Return(MethodInfo method) =>
            __context.Create(method.ReturnParameter);

        private static NullabilityInfo Property(Type type, string name)
        {
            var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                ?? type.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            property.Should().NotBeNull($"{type.Name}.{name} should exist");
            return __context.Create(property);
        }

        private static MethodInfo Method(Type type, string name, params Type[] parameterTypes)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, parameterTypes);
            method.Should().NotBeNull($"{type.Name}.{name} should exist");
            return method;
        }

        private static ConstructorInfo Constructor(Type type, params Type[] parameterTypes)
        {
            var ctor = type.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, parameterTypes);
            ctor.Should().NotBeNull($"{type.Name} constructor should exist");
            return ctor;
        }

        private static void AssertThrowsArgumentNull(string paramName, Action action)
        {
            var exception = Record.Exception(action);
            exception.Should().BeOfType<ArgumentNullException>().Which.ParamName.Should().Be(paramName);
        }

        private static void AssertReadWrite(Type type, string name, NullabilityState state)
        {
            var info = Property(type, name);
            info.ReadState.Should().Be(state, $"{type.Name}.{name} getter");
            info.WriteState.Should().Be(state, $"{type.Name}.{name} setter");
        }

        private static bool HasNotNullIfNotNull(MethodInfo method, string parameterName) =>
            method.ReturnParameter.CustomAttributes.Any(a =>
                a.AttributeType.Name == "NotNullIfNotNullAttribute" &&
                (string)a.ConstructorArguments[0].Value == parameterName);

        private static bool HasNotNullWhenTrue(ParameterInfo parameter) =>
            parameter.CustomAttributes.Any(a =>
                a.AttributeType.Name == "NotNullWhenAttribute" &&
                (bool)a.ConstructorArguments[0].Value);

        private static void AssertNullInNullOut(MethodInfo conversion, string parameterName)
        {
            Param(conversion, 0).ReadState.Should().Be(NullabilityState.Nullable, $"{conversion.DeclaringType.Name} conversion parameter");
            Return(conversion).ReadState.Should().Be(NullabilityState.Nullable, $"{conversion.DeclaringType.Name} conversion return");
            HasNotNullIfNotNull(conversion, parameterName).Should().BeTrue($"{conversion.DeclaringType.Name} conversion should carry [return: NotNullIfNotNull]");
        }

        private static void AssertNonNullConversion(MethodInfo conversion)
        {
            Param(conversion, 0).ReadState.Should().Be(NullabilityState.NotNull, $"{conversion.DeclaringType.Name} conversion parameter");
            Return(conversion).ReadState.Should().Be(NullabilityState.NotNull, $"{conversion.DeclaringType.Name} conversion return");
        }

        // Reads one flag of the compiler-emitted NullableAttribute on a type (position 0 is the base type itself,
        // position 1 its first type argument), falling back to NullableContextAttribute (0 = oblivious).
        private static byte BaseTypeFlag(Type type, int position)
        {
            var attribute = type.CustomAttributes.SingleOrDefault(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.NullableAttribute");
            if (attribute != null)
            {
                var argument = attribute.ConstructorArguments[0];
                return argument.Value is byte b
                    ? b
                    : (byte)((IReadOnlyCollection<CustomAttributeTypedArgument>)argument.Value).ElementAt(position).Value;
            }

            for (var current = type; current != null; current = current.DeclaringType)
            {
                var context = current.CustomAttributes.SingleOrDefault(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.NullableContextAttribute");
                if (context != null)
                {
                    return (byte)context.ConstructorArguments[0].Value;
                }
            }

            return 0;
        }

        private static RenderArgs<BsonDocument> BsonDocumentArgs() => new RenderArgs<BsonDocument>(BsonDocumentSerializer.Instance, BsonSerializer.SerializerRegistry);

        private class Doc
        {
            [BsonElement("n")]
            public string Name { get; set; }

            public int[] Values { get; set; }
        }

        private static RenderArgs<Doc> DocArgs()
        {
            var classMap = new BsonClassMap<Doc>(cm => cm.AutoMap());
            classMap.Freeze();
            return new RenderArgs<Doc>(new BsonClassMapSerializer<Doc>(classMap), BsonSerializer.SerializerRegistry);
        }

        private static BsonDocument SerializeAsElement<TValue>(IBsonSerializer<TValue> serializer, TValue value)
        {
            var document = new BsonDocument();
            using (var writer = new BsonDocumentWriter(document))
            {
                writer.WriteStartDocument();
                writer.WriteName("x");
                serializer.Serialize(BsonSerializationContext.CreateRoot(writer), new BsonSerializationArgs(), value);
                writer.WriteEndDocument();
            }
            return document;
        }

        // ---- RenderArgs / PathRenderArgs ----

        [Fact]
        public void RenderArgs_public_constructor_requires_serializer_and_registry_and_takes_nullable_translation_options()
        {
            var ctor = Constructor(typeof(RenderArgs<BsonDocument>), typeof(IBsonSerializer<BsonDocument>), typeof(IBsonSerializerRegistry), typeof(PathRenderArgs), typeof(bool), typeof(bool), typeof(bool), typeof(ExpressionTranslationOptions));
            Param(ctor, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).ReadState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 6).ReadState.Should().Be(NullabilityState.Nullable);
        }

        [Fact]
        public void RenderArgs_internal_constructor_tolerates_a_null_serialization_domain()
        {
            var ctor = Constructor(typeof(RenderArgs<BsonDocument>), typeof(IBsonSerializer<BsonDocument>), typeof(IBsonSerializationDomain), typeof(PathRenderArgs), typeof(bool), typeof(bool), typeof(bool), typeof(ExpressionTranslationOptions));
            Param(ctor, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).ReadState.Should().Be(NullabilityState.Nullable);
            Param(ctor, 6).ReadState.Should().Be(NullabilityState.Nullable);

            var args = (RenderArgs<BsonDocument>)ctor.Invoke(new object[] { BsonDocumentSerializer.Instance, null, default(PathRenderArgs), false, false, false, null });
            args.SerializationDomain.Should().BeSameAs(BsonSerializer.DefaultSerializationDomain);
            args.SerializerRegistry.Should().NotBeNull();
        }

        [Fact]
        public void RenderArgs_members()
        {
            var type = typeof(RenderArgs<BsonDocument>);
            AssertReadWrite(type, nameof(RenderArgs<BsonDocument>.DocumentSerializer), NullabilityState.NotNull);
            AssertReadWrite(type, nameof(RenderArgs<BsonDocument>.SerializerRegistry), NullabilityState.NotNull);
            AssertReadWrite(type, "SerializationDomain", NullabilityState.NotNull);
            AssertReadWrite(type, nameof(RenderArgs<BsonDocument>.SubPathRoot), NullabilityState.Nullable);
            AssertReadWrite(type, nameof(RenderArgs<BsonDocument>.TranslationOptions), NullabilityState.Nullable);
            Return(type.GetMethod(nameof(RenderArgs<BsonDocument>.GetSerializer)).MakeGenericMethod(typeof(int))).ReadState.Should().Be(NullabilityState.NotNull);
            Param(type.GetMethod(nameof(RenderArgs<BsonDocument>.WithNewDocumentType)).MakeGenericMethod(typeof(int)), 0).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void RenderArgs_guarded_init_accessors_and_default_struct()
        {
            AssertThrowsArgumentNull("value", () => new RenderArgs<BsonDocument>(null, BsonSerializer.SerializerRegistry));
            new RenderArgs<BsonDocument>(BsonDocumentSerializer.Instance, (IBsonSerializationDomain)null).SerializationDomain.Should().BeSameAs(BsonSerializer.DefaultSerializationDomain);
            AssertThrowsArgumentNull("value", () => new RenderArgs<BsonDocument>(BsonDocumentSerializer.Instance, (IBsonSerializerRegistry)null));

            var args = BsonDocumentArgs();
            args.SubPathRoot.Should().BeNull();
            args.TranslationOptions.Should().BeNull();
            (args with { SubPathRoot = "a" }).SubPathRoot.Should().Be("a");
            (args with { SubPathRoot = "a" } with { SubPathRoot = null }).SubPathRoot.Should().BeNull();
            args.WithNewDocumentType(Int32Serializer.Instance).DocumentSerializer.Should().BeSameAs(Int32Serializer.Instance);
            args.GetSerializer<int>().Should().NotBeNull();

            // default(struct) does not count (decision row 80): its reference members read null
            var defaultArgs = default(RenderArgs<BsonDocument>);
            defaultArgs.DocumentSerializer.Should().BeNull();
            defaultArgs.SerializerRegistry.Should().BeNull();
            defaultArgs.SerializationDomain.Should().BeNull();
        }

        [Fact]
        public void PathRenderArgs_prefix_is_nullable_and_defaults_to_null()
        {
            var ctor = Constructor(typeof(PathRenderArgs), typeof(string), typeof(bool));
            Param(ctor, 0).ReadState.Should().Be(NullabilityState.Nullable);
            AssertReadWrite(typeof(PathRenderArgs), nameof(PathRenderArgs.PathPrefix), NullabilityState.Nullable);

            new PathRenderArgs().PathPrefix.Should().BeNull();
            new PathRenderArgs(AllowScalarValueForArray: true).PathPrefix.Should().BeNull();
            new PathRenderArgs("p").PathPrefix.Should().Be("p");
        }

        // ---- RenderedFieldDefinition ----

        [Fact]
        public void RenderedFieldDefinition_members()
        {
            var type = typeof(RenderedFieldDefinition);
            var ctor = Constructor(type, typeof(string), typeof(IBsonSerializer));
            Param(ctor, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).ReadState.Should().Be(NullabilityState.Nullable);
            Property(type, nameof(RenderedFieldDefinition.FieldName)).ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, nameof(RenderedFieldDefinition.FieldSerializer)).ReadState.Should().Be(NullabilityState.Nullable);

            var removeSubPathRoot = Method(type, "RemoveSubPathRoot", typeof(string), typeof(string));
            Param(removeSubPathRoot, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(removeSubPathRoot, 1).ReadState.Should().Be(NullabilityState.Nullable);
            Return(removeSubPathRoot).ReadState.Should().Be(NullabilityState.NotNull);

            AssertThrowsArgumentNull("fieldName", () => new RenderedFieldDefinition(null));
            new RenderedFieldDefinition("a").FieldSerializer.Should().BeNull();
            RenderedFieldDefinition.RemoveSubPathRoot("a.b", null).Should().Be("a.b");
            RenderedFieldDefinition.RemoveSubPathRoot("a.b", "a").Should().Be("b");
        }

        [Fact]
        public void RenderedFieldDefinition_of_TField_members()
        {
            var type = typeof(RenderedFieldDefinition<int>);
            var ctor = Constructor(type, typeof(string), typeof(IBsonSerializer<int>), typeof(IBsonSerializer<int>), typeof(IBsonSerializer));
            Param(ctor, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).ReadState.Should().Be(NullabilityState.Nullable);
            Param(ctor, 2).ReadState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 3).ReadState.Should().Be(NullabilityState.Nullable);
            Property(type, nameof(RenderedFieldDefinition<int>.FieldName)).ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, nameof(RenderedFieldDefinition<int>.FieldSerializer)).ReadState.Should().Be(NullabilityState.Nullable);
            Property(type, nameof(RenderedFieldDefinition<int>.UnderlyingSerializer)).ReadState.Should().Be(NullabilityState.Nullable);
            Property(type, nameof(RenderedFieldDefinition<int>.ValueSerializer)).ReadState.Should().Be(NullabilityState.NotNull);

            AssertThrowsArgumentNull("fieldName", () => new RenderedFieldDefinition<int>(null, null, Int32Serializer.Instance, null));
            AssertThrowsArgumentNull("valueSerializer", () => new RenderedFieldDefinition<int>("a", null, null, null));
        }

        // ---- FieldDefinition family ----

        [Fact]
        public void FieldDefinition_string_conversions_are_null_in_null_out()
        {
            AssertNullInNullOut(Method(typeof(FieldDefinition<BsonDocument>), "op_Implicit", typeof(string)), "fieldName");
            AssertNullInNullOut(Method(typeof(FieldDefinition<BsonDocument, int>), "op_Implicit", typeof(string)), "fieldName");

            FieldDefinition<BsonDocument> untyped = (string)null;
            untyped.Should().BeNull();
            FieldDefinition<BsonDocument, int> typed = (string)null;
            typed.Should().BeNull();
            FieldDefinition<BsonDocument> literal = "a";
            literal.Should().BeOfType<StringFieldDefinition<BsonDocument>>();
            FieldDefinition<BsonDocument, int> typedLiteral = "a";
            typedLiteral.Should().BeOfType<StringFieldDefinition<BsonDocument, int>>();
        }

        [Fact]
        public void FieldDefinition_typed_to_untyped_conversion_is_non_null_in_and_out()
        {
            var conversion = typeof(FieldDefinition<BsonDocument, int>).GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Single(m => m.Name == "op_Implicit" && m.GetParameters()[0].ParameterType == typeof(FieldDefinition<BsonDocument, int>));
            AssertNonNullConversion(conversion);

            AssertThrowsArgumentNull("adaptee", () => { FieldDefinition<BsonDocument> f = (FieldDefinition<BsonDocument, int>)null; });
            FieldDefinition<BsonDocument> adapted = new StringFieldDefinition<BsonDocument, int>("a");
            adapted.Render(BsonDocumentArgs()).FieldName.Should().Be("a");
        }

        [Fact]
        public void FieldDefinition_render_returns_non_null()
        {
            Return(Method(typeof(FieldDefinition<BsonDocument>), "Render", typeof(RenderArgs<BsonDocument>))).ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(typeof(FieldDefinition<BsonDocument, int>), "Render", typeof(RenderArgs<BsonDocument>))).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void ExpressionFieldDefinition_members_are_non_null()
        {
            var untyped = typeof(ExpressionFieldDefinition<BsonDocument>);
            Param(Constructor(untyped, typeof(LambdaExpression)), 0).ReadState.Should().Be(NullabilityState.NotNull);
            Property(untyped, nameof(ExpressionFieldDefinition<BsonDocument>.Expression)).ReadState.Should().Be(NullabilityState.NotNull);

            var typed = typeof(ExpressionFieldDefinition<BsonDocument, int>);
            Param(Constructor(typed, typeof(Expression<Func<BsonDocument, int>>)), 0).ReadState.Should().Be(NullabilityState.NotNull);
            Property(typed, nameof(ExpressionFieldDefinition<BsonDocument, int>.Expression)).ReadState.Should().Be(NullabilityState.NotNull);

            AssertThrowsArgumentNull("expression", () => new ExpressionFieldDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("expression", () => new ExpressionFieldDefinition<BsonDocument, int>(null));
        }

        [Fact]
        public void StringFieldDefinition_members()
        {
            Param(Constructor(typeof(StringFieldDefinition<BsonDocument>), typeof(string)), 0).ReadState.Should().Be(NullabilityState.NotNull);
            var ctor = Constructor(typeof(StringFieldDefinition<BsonDocument, int>), typeof(string), typeof(IBsonSerializer<int>));
            Param(ctor, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).ReadState.Should().Be(NullabilityState.Nullable);

            AssertThrowsArgumentNull("fieldName", () => new StringFieldDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("fieldName", () => new StringFieldDefinition<BsonDocument, int>(null));
        }

        [Fact]
        public void StringFieldDefinition_that_cannot_be_resolved_renders_null_field_and_underlying_serializers()
        {
            var untyped = new StringFieldDefinition<BsonDocument>("a").Render(BsonDocumentArgs());
            untyped.FieldName.Should().Be("a");
            untyped.FieldSerializer.Should().BeNull();

            var typed = new StringFieldDefinition<BsonDocument, int>("a").Render(BsonDocumentArgs());
            typed.FieldName.Should().Be("a");
            typed.FieldSerializer.Should().BeNull();
            typed.UnderlyingSerializer.Should().BeNull();
            typed.ValueSerializer.Should().NotBeNull();

            var missing = new StringFieldDefinition<Doc, int>("Missing").Render(DocArgs());
            missing.FieldName.Should().Be("Missing");
            missing.FieldSerializer.Should().BeNull();
            missing.UnderlyingSerializer.Should().BeNull();

            var missingNested = new StringFieldDefinition<Doc, int>("Missing.x").Render(DocArgs());
            missingNested.FieldName.Should().Be("Missing.x");
            missingNested.UnderlyingSerializer.Should().BeNull();
        }

        [Fact]
        public void StringFieldDefinition_resolves_member_element_names()
        {
            var name = new StringFieldDefinition<Doc, string>("Name").Render(DocArgs());
            name.FieldName.Should().Be("n");
            name.FieldSerializer.Should().NotBeNull();

            var item = new StringFieldDefinition<Doc>("Values.0").Render(DocArgs());
            item.FieldName.Should().Be("Values.0");
            item.FieldSerializer.Should().NotBeNull();
        }

        [Fact]
        public void StringFieldDefinitionHelper_and_adapter_signatures()
        {
            var resolve = typeof(StringFieldDefinitionHelper).GetMethod("Resolve").MakeGenericMethod(typeof(BsonDocument));
            Param(resolve, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(resolve, 1).ReadState.Should().Be(NullabilityState.NotNull);
            Param(resolve, 2).ReadState.Should().Be(NullabilityState.NotNull);
            Param(resolve, 3).ReadState.Should().Be(NullabilityState.Nullable);

            Param(Constructor(typeof(UntypedFieldDefinitionAdapter<BsonDocument, int>), typeof(FieldDefinition<BsonDocument, int>)), 0).ReadState.Should().Be(NullabilityState.NotNull);
        }

        // ---- FieldValueSerializerHelper ----

        [Fact]
        public void FieldValueSerializerHelper_GetSerializerForValueType_is_non_null()
        {
            var type = typeof(FieldValueSerializerHelper);
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == nameof(FieldValueSerializerHelper.GetSerializerForValueType)))
            {
                Param(method, 0).ReadState.Should().Be(NullabilityState.NotNull);
                Param(method, 1).ReadState.Should().Be(NullabilityState.NotNull);
                Param(method, 2).ReadState.Should().Be(NullabilityState.NotNull);
                Return(method).ReadState.Should().Be(NullabilityState.NotNull);
            }

            FieldValueSerializerHelper.GetSerializerForValueType(Int32Serializer.Instance, BsonSerializer.SerializerRegistry, typeof(int)).Should().BeSameAs(Int32Serializer.Instance);
        }

        [Fact]
        public void FieldValueSerializerHelper_IEnumerableSerializer_maps_null_to_bson_null()
        {
            var type = typeof(FieldValueSerializerHelper.IEnumerableSerializer<int>);
            BaseTypeFlag(type, 1).Should().Be(2, "SerializerBase<IEnumerable<TItem>?> (row 3: null serializes as BSON null)");
            Param(Constructor(type, typeof(IBsonSerializer<int>)), 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(Method(type, "Serialize", typeof(BsonSerializationContext), typeof(BsonSerializationArgs), typeof(IEnumerable<int>)), 2).ReadState.Should().Be(NullabilityState.Nullable);
            Param(Method(type, "Equals", typeof(object)), 0).ReadState.Should().Be(NullabilityState.Nullable);
            var tryGet = type.GetMethod("TryGetItemSerializationInfo");
            Param(tryGet, 0).ReadState.Should().Be(NullabilityState.Nullable);
            HasNotNullWhenTrue(tryGet.GetParameters()[0]).Should().BeTrue();

            var serializer = new FieldValueSerializerHelper.IEnumerableSerializer<int>(Int32Serializer.Instance);
            SerializeAsElement<IEnumerable<int>>(serializer, null)["x"].Should().Be(BsonNull.Value);
            SerializeAsElement<IEnumerable<int>>(serializer, new[] { 1, 2 })["x"].Should().Be(new BsonArray { 1, 2 });
            serializer.TryGetItemSerializationInfo(out var info).Should().BeTrue();
            info.ElementName.Should().BeNull();
            info.Serializer.Should().BeSameAs(Int32Serializer.Instance);
            serializer.Equals(null).Should().BeFalse();
        }

        [Fact]
        public void FieldValueSerializerHelper_converting_serializers()
        {
            var convertIfPossible = typeof(FieldValueSerializerHelper.ConvertIfPossibleSerializer<string, int>);
            var ctor = Constructor(convertIfPossible, typeof(IBsonSerializer<int>), typeof(IBsonSerializerRegistry));
            Param(ctor, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).ReadState.Should().Be(NullabilityState.NotNull);
            Param(Method(convertIfPossible, "Equals", typeof(object)), 0).ReadState.Should().Be(NullabilityState.Nullable);

            var enumConverting = typeof(FieldValueSerializerHelper.EnumConvertingSerializer<int, DayOfWeek>);
            Param(Constructor(enumConverting, typeof(IBsonSerializer<DayOfWeek>)), 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(Method(enumConverting, "Equals", typeof(object)), 0).ReadState.Should().Be(NullabilityState.Nullable);

            var nullableEnumConverting = typeof(FieldValueSerializerHelper.NullableEnumConvertingSerializer<int, DayOfWeek>);
            Param(Constructor(nullableEnumConverting, typeof(IBsonSerializer<DayOfWeek>)), 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(Method(nullableEnumConverting, "Equals", typeof(object)), 0).ReadState.Should().Be(NullabilityState.Nullable);

            new FieldValueSerializerHelper.ConvertIfPossibleSerializer<string, int>(Int32Serializer.Instance, BsonSerializer.SerializerRegistry).Equals(null).Should().BeFalse();
            SerializeAsElement(new FieldValueSerializerHelper.ConvertIfPossibleSerializer<string, string>(new StringSerializer(), BsonSerializer.SerializerRegistry), null)["x"].Should().Be(BsonNull.Value);
        }

        // ---- NoPipelineInput ----

        [Fact]
        public void NoPipelineInputSerializer_members()
        {
            var type = typeof(NoPipelineInputSerializer);
            Param(Method(type, "Equals", typeof(object)), 0).ReadState.Should().Be(NullabilityState.Nullable);
            var tryGet = Method(type, nameof(NoPipelineInputSerializer.TryGetMemberSerializationInfo), typeof(string), typeof(BsonSerializationInfo).MakeByRefType());
            Param(tryGet, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(tryGet, 1).ReadState.Should().Be(NullabilityState.Nullable);
            HasNotNullWhenTrue(tryGet.GetParameters()[1]).Should().BeTrue();
            var explicitSerialize = type.GetMethod("MongoDB.Bson.Serialization.IBsonSerializer.Serialize", BindingFlags.NonPublic | BindingFlags.Instance);
            explicitSerialize.Should().NotBeNull();
            Param(explicitSerialize, 2).ReadState.Should().Be(NullabilityState.Nullable);
            Property(type, nameof(NoPipelineInputSerializer.Instance)).ReadState.Should().Be(NullabilityState.NotNull);

            NoPipelineInputSerializer.Instance.TryGetMemberSerializationInfo("x", out var info).Should().BeFalse();
            info.Should().BeNull();
            NoPipelineInputSerializer.Instance.Equals(null).Should().BeFalse();
            NoPipelineInputSerializer.Instance.Equals(NoPipelineInputSerializer.Instance).Should().BeTrue();
        }

        // ---- AggregateExpressionDefinition ----

        [Fact]
        public void AggregateExpressionDefinition_conversions_are_non_null_and_throw_for_null()
        {
            var type = typeof(AggregateExpressionDefinition<BsonDocument, int>);
            AssertNonNullConversion(Method(type, "op_Implicit", typeof(BsonValue)));
            AssertNonNullConversion(Method(type, "op_Implicit", typeof(string)));
            Return(Method(type, "Render", typeof(RenderArgs<BsonDocument>))).ReadState.Should().Be(NullabilityState.NotNull);

            AssertThrowsArgumentNull("expression", () => { AggregateExpressionDefinition<BsonDocument, int> e = (BsonValue)null; });
            AssertThrowsArgumentNull("expression", () => { AggregateExpressionDefinition<BsonDocument, int> e = (string)null; });
            Record.Exception(() => { AggregateExpressionDefinition<BsonDocument, int> e = ""; }).Should().BeOfType<ArgumentException>();
            AggregateExpressionDefinition<BsonDocument, int> parsed = "{ $add : [1, 2] }";
            parsed.Render(BsonDocumentArgs()).Should().Be(BsonDocument.Parse("{ $add : [1, 2] }"));
        }

        [Fact]
        public void AggregateExpressionDefinition_subclasses()
        {
            Param(Constructor(typeof(BsonValueAggregateExpressionDefinition<BsonDocument, int>), typeof(BsonValue)), 0).ReadState.Should().Be(NullabilityState.NotNull);

            var expressionType = typeof(ExpressionAggregateExpressionDefinition<BsonDocument, int>);
            Param(Constructor(expressionType, typeof(Expression<Func<BsonDocument, int>>)), 0).ReadState.Should().Be(NullabilityState.NotNull);
            var internalCtor = expressionType.GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).Single();
            Param(internalCtor, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(internalCtor, 1).ReadState.Should().Be(NullabilityState.Nullable);

            var documentsCtor = Constructor(typeof(DocumentsAggregateExpressionDefinition<BsonDocument>), typeof(IEnumerable<BsonDocument>), typeof(IBsonSerializer<BsonDocument>));
            Param(documentsCtor, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(documentsCtor, 1).ReadState.Should().Be(NullabilityState.Nullable);

            AssertThrowsArgumentNull("expression", () => new BsonValueAggregateExpressionDefinition<BsonDocument, int>(null));
            AssertThrowsArgumentNull("expression", () => new ExpressionAggregateExpressionDefinition<BsonDocument, int>(null));
            AssertThrowsArgumentNull("documents", () => new DocumentsAggregateExpressionDefinition<BsonDocument>(null));
            var documents = new DocumentsAggregateExpressionDefinition<BsonDocument>(new[] { new BsonDocument("a", 1) });
            documents.Render(new RenderArgs<NoPipelineInput>(NoPipelineInputSerializer.Instance, BsonSerializer.SerializerRegistry)).Should().Be(new BsonArray { new BsonDocument("a", 1) });
        }

        // ---- ArrayFilterDefinition ----

        [Fact]
        public void ArrayFilterDefinition_conversions_are_null_in_null_out()
        {
            var type = typeof(ArrayFilterDefinition<BsonDocument>);
            AssertNullInNullOut(Method(type, "op_Implicit", typeof(BsonDocument)), "document");
            AssertNullInNullOut(Method(type, "op_Implicit", typeof(string)), "json");

            ArrayFilterDefinition<BsonDocument> fromDocument = (BsonDocument)null;
            fromDocument.Should().BeNull();
            ArrayFilterDefinition<BsonDocument> fromJson = (string)null;
            fromJson.Should().BeNull();
            ArrayFilterDefinition<BsonDocument> literal = "{ 'e.x' : 1 }";
            literal.Should().BeOfType<JsonArrayFilterDefinition<BsonDocument>>();
        }

        [Fact]
        public void ArrayFilterDefinition_render_takes_a_nullable_item_serializer()
        {
            Property(typeof(ArrayFilterDefinition), nameof(ArrayFilterDefinition.ItemType)).ReadState.Should().Be(NullabilityState.NotNull);
            var untypedRender = Method(typeof(ArrayFilterDefinition), "Render", typeof(IBsonSerializer), typeof(IBsonSerializerRegistry));
            Param(untypedRender, 0).ReadState.Should().Be(NullabilityState.Nullable);
            Param(untypedRender, 1).ReadState.Should().Be(NullabilityState.NotNull);
            Return(untypedRender).ReadState.Should().Be(NullabilityState.NotNull);
            var typedRender = Method(typeof(ArrayFilterDefinition<BsonDocument>), "Render", typeof(IBsonSerializer<BsonDocument>), typeof(IBsonSerializerRegistry));
            Param(typedRender, 0).ReadState.Should().Be(NullabilityState.Nullable);
            Param(typedRender, 1).ReadState.Should().Be(NullabilityState.NotNull);
            Return(typedRender).ReadState.Should().Be(NullabilityState.NotNull);

            // the driver's two render sites (MongoCollectionImpl.RenderArrayFilters, ClientBulkWriteOpsSectionFormatter) pass a null item serializer
            ArrayFilterDefinition bsonDocumentFilter = new BsonDocumentArrayFilterDefinition<BsonDocument>(new BsonDocument("e.x", 1));
            bsonDocumentFilter.Render(null, BsonSerializer.SerializerRegistry).Should().Be(new BsonDocument("e.x", 1));
            ArrayFilterDefinition jsonFilter = new JsonArrayFilterDefinition<BsonDocument>("{ 'e.x' : 1 }");
            jsonFilter.Render(null, BsonSerializer.SerializerRegistry).Should().Be(new BsonDocument("e.x", 1));
        }

        [Fact]
        public void ArrayFilterDefinition_subclasses_are_non_null()
        {
            var bsonDocumentType = typeof(BsonDocumentArrayFilterDefinition<BsonDocument>);
            Param(Constructor(bsonDocumentType, typeof(BsonDocument)), 0).ReadState.Should().Be(NullabilityState.NotNull);
            Property(bsonDocumentType, nameof(BsonDocumentArrayFilterDefinition<BsonDocument>.Document)).ReadState.Should().Be(NullabilityState.NotNull);
            var jsonType = typeof(JsonArrayFilterDefinition<BsonDocument>);
            Param(Constructor(jsonType, typeof(string)), 0).ReadState.Should().Be(NullabilityState.NotNull);
            Property(jsonType, nameof(JsonArrayFilterDefinition<BsonDocument>.Document)).ReadState.Should().Be(NullabilityState.NotNull);
            Property(jsonType, nameof(JsonArrayFilterDefinition<BsonDocument>.Json)).ReadState.Should().Be(NullabilityState.NotNull);

            AssertThrowsArgumentNull("document", () => new BsonDocumentArrayFilterDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("json", () => new JsonArrayFilterDefinition<BsonDocument>(null));
        }

        // ---- Command ----

        [Fact]
        public void Command_conversions_are_non_null_and_throw_for_null()
        {
            var type = typeof(Command<BsonDocument>);
            AssertNonNullConversion(Method(type, "op_Implicit", typeof(BsonDocument)));
            AssertNonNullConversion(Method(type, "op_Implicit", typeof(string)));
            var render = Method(type, "Render", typeof(IBsonSerializerRegistry));
            Param(render, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Return(render).ReadState.Should().Be(NullabilityState.NotNull);

            AssertThrowsArgumentNull("document", () => { Command<BsonDocument> c = (BsonDocument)null; });
            AssertThrowsArgumentNull("json", () => { Command<BsonDocument> c = (string)null; });
            Command<BsonDocument> ping = "{ ping : 1 }";
            ping.Render(BsonSerializer.SerializerRegistry).Document.Should().Be(new BsonDocument("ping", 1));
        }

        [Fact]
        public void Command_subclasses_have_nullable_result_serializers()
        {
            foreach (var (type, firstParameterType) in new[]
            {
                (typeof(BsonDocumentCommand<BsonDocument>), typeof(BsonDocument)),
                (typeof(JsonCommand<BsonDocument>), typeof(string)),
                (typeof(ObjectCommand<BsonDocument>), typeof(object))
            })
            {
                var ctor = Constructor(type, firstParameterType, typeof(IBsonSerializer<BsonDocument>));
                Param(ctor, 0).ReadState.Should().Be(NullabilityState.NotNull, type.Name);
                Param(ctor, 1).ReadState.Should().Be(NullabilityState.Nullable, type.Name);
                Property(type, "ResultSerializer").ReadState.Should().Be(NullabilityState.Nullable, type.Name);
            }
            Property(typeof(BsonDocumentCommand<BsonDocument>), nameof(BsonDocumentCommand<BsonDocument>.Document)).ReadState.Should().Be(NullabilityState.NotNull);
            Property(typeof(JsonCommand<BsonDocument>), nameof(JsonCommand<BsonDocument>.Json)).ReadState.Should().Be(NullabilityState.NotNull);
            Property(typeof(ObjectCommand<BsonDocument>), nameof(ObjectCommand<BsonDocument>.Object)).ReadState.Should().Be(NullabilityState.NotNull);

            var renderedCtor = Constructor(typeof(RenderedCommand<BsonDocument>), typeof(BsonDocument), typeof(IBsonSerializer<BsonDocument>));
            Param(renderedCtor, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(renderedCtor, 1).ReadState.Should().Be(NullabilityState.NotNull);
            Property(typeof(RenderedCommand<BsonDocument>), nameof(RenderedCommand<BsonDocument>.Document)).ReadState.Should().Be(NullabilityState.NotNull);
            Property(typeof(RenderedCommand<BsonDocument>), nameof(RenderedCommand<BsonDocument>.ResultSerializer)).ReadState.Should().Be(NullabilityState.NotNull);

            new BsonDocumentCommand<BsonDocument>(new BsonDocument("ping", 1)).ResultSerializer.Should().BeNull();
            new JsonCommand<BsonDocument>("{ ping : 1 }").Render(BsonSerializer.SerializerRegistry).ResultSerializer.Should().NotBeNull();
            AssertThrowsArgumentNull("document", () => new BsonDocumentCommand<BsonDocument>(null));
            AssertThrowsArgumentNull("json", () => new JsonCommand<BsonDocument>(null));
            AssertThrowsArgumentNull("obj", () => new ObjectCommand<BsonDocument>(null));
            AssertThrowsArgumentNull("document", () => new RenderedCommand<BsonDocument>(null, BsonDocumentSerializer.Instance));
            AssertThrowsArgumentNull("resultSerializer", () => new RenderedCommand<BsonDocument>(new BsonDocument(), null));
        }

        // ---- Task 2: definition base types ----

        // Sweeps every public/protected constructor, method (including operators) and property declared on the
        // (open generic) type: each parameter and return whose type is neither a value type nor a bare type
        // parameter must be NotNull, except the allow-listed keys, which must be Nullable. Keys are
        // "Name(paramNames).paramName", "Name(paramNames).return" and "PropertyName".
        private static void AssertSweep(Type type, params string[] nullable) => AssertSweepCore(type, typedKeys: false, nullable);

        // Same sweep, for types whose overloads share parameter names (the builders): keys name the parameter
        // types instead, "Name(ParamTypeName,...).paramName" (Type.Name, for example "FieldDefinition`1").
        private static void AssertTypedSweep(Type type, params string[] nullable) => AssertSweepCore(type, typedKeys: true, nullable);

        private static void AssertSweepCore(Type type, bool typedKeys, string[] nullable)
        {
            var expectedNullable = new HashSet<string>(nullable);
            var seen = new HashSet<string>();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

            void Check(string key, Type memberType, Func<NullabilityState> state)
            {
                if (memberType.IsGenericParameter || memberType.IsValueType)
                {
                    return;
                }

                var isNullable = expectedNullable.Contains(key);
                if (isNullable)
                {
                    seen.Add(key);
                }
                state().Should().Be(isNullable ? NullabilityState.Nullable : NullabilityState.NotNull, $"{type.Name} {key}");
            }

            static bool IsVisible(MethodBase m) => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly;

            foreach (var method in type.GetConstructors(flags).Cast<MethodBase>().Concat(type.GetMethods(flags)))
            {
                if (!IsVisible(method) || (method.IsSpecialName && (method.Name.StartsWith("get_") || method.Name.StartsWith("set_"))))
                {
                    continue;
                }

                var name = $"{method.Name}({string.Join(",", method.GetParameters().Select(p => typedKeys ? p.ParameterType.Name : p.Name))})";
                foreach (var parameter in method.GetParameters())
                {
                    Check($"{name}.{parameter.Name}", parameter.ParameterType, () => __context.Create(parameter).ReadState);
                }
                if (method is MethodInfo methodInfo && methodInfo.ReturnType != typeof(void))
                {
                    Check($"{name}.return", methodInfo.ReturnType, () => __context.Create(methodInfo.ReturnParameter).ReadState);
                }
            }

            foreach (var property in type.GetProperties(flags))
            {
                var getter = property.GetGetMethod(nonPublic: true);
                if (getter != null && IsVisible(getter))
                {
                    Check(property.Name, property.PropertyType, () => __context.Create(property).ReadState);
                }
            }

            expectedNullable.Except(seen).Should().BeEmpty($"every allow-listed member of {type.Name} should exist");
        }

        private static NullabilityState ElementState(NullabilityInfo info) => info.GenericTypeArguments.Length > 0 ? info.GenericTypeArguments[0].ReadState : info.ElementType.ReadState;

        private static readonly string[] __nullInNullOutDocumentAndJson =
        {
            "op_Implicit(document).document", "op_Implicit(document).return", "op_Implicit(json).json", "op_Implicit(json).return"
        };

        private static void AssertConversionAttributes(Type type, params string[] parameterNames)
        {
            foreach (var parameterName in parameterNames)
            {
                var conversions = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Where(m => m.Name == "op_Implicit" && m.GetParameters()[0].Name == parameterName)
                    .ToList();
                conversions.Should().NotBeEmpty($"{type.Name} conversion from {parameterName}");
                foreach (var conversion in conversions)
                {
                    HasNotNullIfNotNull(conversion, parameterName).Should().BeTrue($"{type.Name} conversion from {conversion.GetParameters()[0].ParameterType.Name}");
                }
            }
        }

        [Fact]
        public void FilterDefinition_state()
        {
            AssertSweep(typeof(FilterDefinition<>), __nullInNullOutDocumentAndJson.Concat(new[] { "op_Implicit(predicate).predicate", "op_Implicit(predicate).return" }).ToArray());
            AssertConversionAttributes(typeof(FilterDefinition<>), "document", "json", "predicate");
            AssertSweep(typeof(BsonDocumentFilterDefinition<>));
            AssertSweep(typeof(ExpressionFilterDefinition<>));
            AssertSweep(typeof(JsonFilterDefinition<>));
            AssertSweep(typeof(ObjectFilterDefinition<>));
            AssertSweep(typeof(FilterDefinition<>).Assembly.GetType("MongoDB.Driver.EmptyFilterDefinition`1"));
        }

        [Fact]
        public void FilterDefinition_conversions_and_operators_behavior()
        {
            FilterDefinition<BsonDocument> fromNullDocument = (BsonDocument)null;
            fromNullDocument.Should().BeNull();
            FilterDefinition<BsonDocument> fromNullJson = (string)null;
            fromNullJson.Should().BeNull();
            FilterDefinition<BsonDocument> fromNullPredicate = (Expression<Func<BsonDocument, bool>>)null;
            fromNullPredicate.Should().BeNull();
            FilterDefinition<BsonDocument> fromDocument = new BsonDocument("a", 1);
            fromDocument.Should().BeOfType<BsonDocumentFilterDefinition<BsonDocument>>();
            FilterDefinition<BsonDocument> fromJson = "{ a : 1 }";
            fromJson.Should().BeOfType<JsonFilterDefinition<BsonDocument>>();
            FilterDefinition<BsonDocument> fromPredicate = (Expression<Func<BsonDocument, bool>>)(x => x["a"] == 1);
            fromPredicate.Should().BeOfType<ExpressionFilterDefinition<BsonDocument>>();

            var args = BsonDocumentArgs();
            FilterDefinition<BsonDocument>.Empty.Render(args).Should().Be(new BsonDocument());
            (FilterDefinition<BsonDocument>.Empty & fromDocument).Render(args).Should().Be(new BsonDocument("a", 1));
            (fromDocument | fromJson).Render(args).Should().Be(BsonDocument.Parse("{ $or : [{ a : 1 }, { a : 1 }] }"));
            (!fromDocument).Render(args).Should().Be(BsonDocument.Parse("{ a : { $ne : 1 } }"));

            // the operands are stored and dereferenced at render (operator ! guards)
            var andWithNull = fromDocument & null;
            Record.Exception(() => andWithNull.Render(args)).Should().BeOfType<NullReferenceException>();
            var orWithNull = fromDocument | null;
            Record.Exception(() => orWithNull.Render(args)).Should().BeOfType<NullReferenceException>();
            AssertThrowsArgumentNull("filter", () => { var notNull = !(FilterDefinition<BsonDocument>)null; });

            AssertThrowsArgumentNull("document", () => new BsonDocumentFilterDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("expression", () => new ExpressionFilterDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("json", () => new JsonFilterDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("obj", () => new ObjectFilterDefinition<BsonDocument>(null));
        }

        [Fact]
        public void SortDefinition_state_and_behavior()
        {
            AssertSweep(typeof(SortDefinition<>), __nullInNullOutDocumentAndJson);
            AssertConversionAttributes(typeof(SortDefinition<>), "document", "json");
            Return(Method(typeof(SortDefinition<BsonDocument>), "RenderAsBsonValue", typeof(RenderArgs<BsonDocument>))).ReadState.Should().Be(NullabilityState.NotNull);
            AssertSweep(typeof(BsonDocumentSortDefinition<>));
            AssertSweep(typeof(JsonSortDefinition<>));
            AssertSweep(typeof(ObjectSortDefinition<>));
            var render = Method(typeof(SortDefinition<>).Assembly.GetType("MongoDB.Driver.SortDirectionExtensions"), "Render", typeof(SortDirection));
            Return(render).ReadState.Should().Be(NullabilityState.NotNull);

            SortDefinition<BsonDocument> fromNullDocument = (BsonDocument)null;
            fromNullDocument.Should().BeNull();
            SortDefinition<BsonDocument> fromNullJson = (string)null;
            fromNullJson.Should().BeNull();
            SortDefinition<BsonDocument> fromJson = "{ a : 1 }";
            fromJson.Render(BsonDocumentArgs()).Should().Be(new BsonDocument("a", 1));
            SortDefinition<BsonDocument> fromDocument = new BsonDocument("a", -1);
            fromDocument.Should().BeOfType<BsonDocumentSortDefinition<BsonDocument>>();
            render.Invoke(null, new object[] { SortDirection.Descending }).Should().Be(new BsonInt32(-1));

            AssertThrowsArgumentNull("document", () => new BsonDocumentSortDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("json", () => new JsonSortDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("obj", () => new ObjectSortDefinition<BsonDocument>(null));
        }

        [Fact]
        public void IndexKeysDefinition_state_and_behavior()
        {
            AssertSweep(typeof(IndexKeysDefinition<>), __nullInNullOutDocumentAndJson);
            AssertConversionAttributes(typeof(IndexKeysDefinition<>), "document", "json");
            AssertSweep(typeof(BsonDocumentIndexKeysDefinition<>));
            AssertSweep(typeof(JsonIndexKeysDefinition<>));

            IndexKeysDefinition<BsonDocument> fromNullDocument = (BsonDocument)null;
            fromNullDocument.Should().BeNull();
            IndexKeysDefinition<BsonDocument> fromNullJson = (string)null;
            fromNullJson.Should().BeNull();
            IndexKeysDefinition<BsonDocument> fromJson = "{ a : 1 }";
            fromJson.Render(BsonDocumentArgs()).Should().Be(new BsonDocument("a", 1));
            IndexKeysDefinition<BsonDocument> fromDocument = new BsonDocument("a", 1);
            fromDocument.Should().BeOfType<BsonDocumentIndexKeysDefinition<BsonDocument>>();

            AssertThrowsArgumentNull("document", () => new BsonDocumentIndexKeysDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("json", () => new JsonIndexKeysDefinition<BsonDocument>(null));
        }

        [Fact]
        public void UpdateDefinition_state()
        {
            AssertSweep(typeof(UpdateDefinition<>), __nullInNullOutDocumentAndJson.Concat(new[] { "op_Implicit(pipeline).pipeline", "op_Implicit(pipeline).return" }).ToArray());
            AssertConversionAttributes(typeof(UpdateDefinition<>), "document", "json", "pipeline");
            AssertSweep(typeof(PipelineUpdateDefinition<>), "ToString(inputSerializer,serializerRegistry,translationOptions).translationOptions");
            AssertSweep(typeof(BsonDocumentUpdateDefinition<>));
            AssertSweep(typeof(JsonUpdateDefinition<>));
            AssertSweep(typeof(ObjectUpdateDefinition<>));
        }

        [Fact]
        public void UpdateDefinition_behavior()
        {
            UpdateDefinition<BsonDocument> fromNullDocument = (BsonDocument)null;
            fromNullDocument.Should().BeNull();
            UpdateDefinition<BsonDocument> fromNullJson = (string)null;
            fromNullJson.Should().BeNull();
            UpdateDefinition<BsonDocument> fromNullPipeline = (PipelineDefinition<BsonDocument, BsonDocument>)null;
            fromNullPipeline.Should().BeNull();
            UpdateDefinition<BsonDocument> fromJson = "{ $set : { a : 1 } }";
            fromJson.Render(BsonDocumentArgs()).Should().Be(BsonDocument.Parse("{ $set : { a : 1 } }"));
            UpdateDefinition<BsonDocument> fromDocument = new BsonDocument("$set", new BsonDocument("a", 1));
            fromDocument.Should().BeOfType<BsonDocumentUpdateDefinition<BsonDocument>>();
            UpdateDefinition<BsonDocument> fromPipeline = new PipelineStagePipelineDefinition<BsonDocument, BsonDocument>(new IPipelineStageDefinition[] { new BsonDocumentPipelineStageDefinition<BsonDocument, BsonDocument>(BsonDocument.Parse("{ $set : { a : 1 } }")) });
            var pipelineUpdate = fromPipeline.Should().BeOfType<PipelineUpdateDefinition<BsonDocument>>().Subject;
            pipelineUpdate.Render(BsonDocumentArgs()).Should().Be(BsonArray.Create(new[] { BsonDocument.Parse("{ $set : { a : 1 } }") }));
            pipelineUpdate.ToString(BsonDocumentSerializer.Instance, BsonSerializer.SerializerRegistry, translationOptions: null).Should().Contain("$set");

            AssertThrowsArgumentNull("pipeline", () => new PipelineUpdateDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("document", () => new BsonDocumentUpdateDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("json", () => new JsonUpdateDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("obj", () => new ObjectUpdateDefinition<BsonDocument>(null));
        }

        [Fact]
        public void ProjectionDefinition_state()
        {
            var renderedType = typeof(RenderedProjectionDefinition<>);
            AssertSweep(renderedType, ".ctor(document,projectionSerializer).document", "Document");

            AssertSweep(typeof(ProjectionDefinition<>), __nullInNullOutDocumentAndJson);
            AssertConversionAttributes(typeof(ProjectionDefinition<>), "document", "json");
            AssertSweep(typeof(ProjectionDefinition<,>), __nullInNullOutDocumentAndJson);
            AssertConversionAttributes(typeof(ProjectionDefinition<,>), "document", "json");
            HasNotNullIfNotNull(typeof(ProjectionDefinition<,>).GetMethods().Single(m => m.Name == "op_Implicit" && m.GetParameters()[0].Name == "projection"), "projection").Should().BeFalse();

            AssertSweep(typeof(BsonDocumentProjectionDefinition<>));
            AssertSweep(typeof(BsonDocumentProjectionDefinition<,>), ".ctor(document,projectionSerializer).projectionSerializer", "ProjectionSerializer");
            AssertSweep(typeof(FindExpressionProjectionDefinition<,>));
            AssertSweep(typeof(JsonProjectionDefinition<>));
            AssertSweep(typeof(JsonProjectionDefinition<,>), ".ctor(json,projectionSerializer).projectionSerializer", "ProjectionSerializer");
            AssertSweep(typeof(ObjectProjectionDefinition<>));
            AssertSweep(typeof(ObjectProjectionDefinition<,>), ".ctor(obj,projectionSerializer).projectionSerializer", "ProjectionSerializer");
            AssertSweep(typeof(ClientSideDeserializationProjectionDefinition<,>), ".ctor(projectionSerializer).projectionSerializer", "ResultSerializer");
            AssertSweep(typeof(ProjectionDefinition<>).Assembly.GetType("MongoDB.Driver.KnownResultTypeProjectionDefinitionAdapter`2"), ".ctor(projection,projectionSerializer).projectionSerializer", "ResultSerializer");
        }

        [Fact]
        public void ProjectionDefinition_behavior()
        {
            var args = BsonDocumentArgs();

            ProjectionDefinition<BsonDocument> untypedFromNullDocument = (BsonDocument)null;
            untypedFromNullDocument.Should().BeNull();
            ProjectionDefinition<BsonDocument> untypedFromNullJson = (string)null;
            untypedFromNullJson.Should().BeNull();
            ProjectionDefinition<BsonDocument, BsonDocument> typedFromNullDocument = (BsonDocument)null;
            typedFromNullDocument.Should().BeNull();
            ProjectionDefinition<BsonDocument, BsonDocument> typedFromNullJson = (string)null;
            typedFromNullJson.Should().BeNull();
            ProjectionDefinition<BsonDocument> untypedFromJson = "{ a : 1 }";
            untypedFromJson.Render(args).Should().Be(new BsonDocument("a", 1));
            ProjectionDefinition<BsonDocument> untypedFromDocument = new BsonDocument("a", 1);
            untypedFromDocument.Should().BeOfType<BsonDocumentProjectionDefinition<BsonDocument>>();
            ProjectionDefinition<BsonDocument, BsonDocument> typedFromJson = "{ a : 1 }";
            typedFromJson.Render(args).Document.Should().Be(new BsonDocument("a", 1));
            ProjectionDefinition<BsonDocument, BsonDocument> typedFromDocument = new BsonDocument("a", 1);
            typedFromDocument.Should().BeOfType<BsonDocumentProjectionDefinition<BsonDocument, BsonDocument>>();

            // untyped to typed: the adapter guards
            ProjectionDefinition<BsonDocument, BsonDocument> adapted = untypedFromJson;
            adapted.Render(args).Document.Should().Be(new BsonDocument("a", 1));
            AssertThrowsArgumentNull("projection", () => { ProjectionDefinition<BsonDocument, BsonDocument> p = (ProjectionDefinition<BsonDocument>)null; });

            // a client-side projection and the identity projection render a null Document
            var clientSide = new ClientSideDeserializationProjectionDefinition<BsonDocument, BsonDocument>();
            clientSide.ResultSerializer.Should().BeNull();
            var renderedClientSide = clientSide.Render(args);
            renderedClientSide.Document.Should().BeNull();
            renderedClientSide.ProjectionSerializer.Should().NotBeNull();
            new FindExpressionProjectionDefinition<BsonDocument, BsonDocument>(x => x).Render(args).Document.Should().BeNull();
            new RenderedProjectionDefinition<BsonDocument>(null, BsonDocumentSerializer.Instance).Document.Should().BeNull();
            AssertThrowsArgumentNull("projectionSerializer", () => new RenderedProjectionDefinition<BsonDocument>(new BsonDocument(), null));

            // optional projection serializers are stored as is and fall back at render
            new BsonDocumentProjectionDefinition<BsonDocument, BsonDocument>(new BsonDocument("a", 1)).ProjectionSerializer.Should().BeNull();
            new JsonProjectionDefinition<BsonDocument, BsonDocument>("{ a : 1 }").ProjectionSerializer.Should().BeNull();
            var objectProjection = new ObjectProjectionDefinition<BsonDocument, BsonDocument>(new BsonDocument("a", 1));
            objectProjection.ProjectionSerializer.Should().BeNull();
            objectProjection.Render(args).ProjectionSerializer.Should().NotBeNull();

            AssertThrowsArgumentNull("document", () => new BsonDocumentProjectionDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("document", () => new BsonDocumentProjectionDefinition<BsonDocument, BsonDocument>(null));
            AssertThrowsArgumentNull("expression", () => new FindExpressionProjectionDefinition<BsonDocument, BsonDocument>(null));
            AssertThrowsArgumentNull("json", () => new JsonProjectionDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("json", () => new JsonProjectionDefinition<BsonDocument, BsonDocument>(null));
            AssertThrowsArgumentNull("obj", () => new ObjectProjectionDefinition<BsonDocument>(null));
            AssertThrowsArgumentNull("obj", () => new ObjectProjectionDefinition<BsonDocument, BsonDocument>(null));
        }

        [Fact]
        public void SetFieldDefinitions_state_and_behavior()
        {
            AssertSweep(typeof(SetFieldDefinition<>));
            AssertSweep(typeof(ConstantSetFieldDefinition<,>));
            AssertSweep(typeof(SetFieldDefinitions<>));
            AssertSweep(typeof(ListSetFieldDefinitions<>));
            AssertSweep(typeof(ExpressionSetFieldDefinitions<,>));
            ElementState(Param(Constructor(typeof(ListSetFieldDefinitions<BsonDocument>), typeof(IEnumerable<SetFieldDefinition<BsonDocument>>)), 0)).Should().Be(NullabilityState.NotNull);
            ElementState(Property(typeof(ListSetFieldDefinitions<BsonDocument>), nameof(ListSetFieldDefinitions<BsonDocument>.List))).Should().Be(NullabilityState.NotNull);

            var args = BsonDocumentArgs();
            var constant = new ConstantSetFieldDefinition<BsonDocument, string>("a", null);
            constant.Render(args).Should().Be(new BsonElement("a", BsonNull.Value));
            new ListSetFieldDefinitions<BsonDocument>(new SetFieldDefinition<BsonDocument>[] { constant }).Render(args).Should().Be(new BsonDocument("a", BsonNull.Value));
            var withNullElement = new ListSetFieldDefinitions<BsonDocument>(new SetFieldDefinition<BsonDocument>[] { null });
            Record.Exception(() => withNullElement.Render(args)).Should().BeOfType<NullReferenceException>();

            AssertThrowsArgumentNull("field", () => new ConstantSetFieldDefinition<BsonDocument, int>(null, 1));
            AssertThrowsArgumentNull("setFieldDefinitions", () => new ListSetFieldDefinitions<BsonDocument>(null));
            AssertThrowsArgumentNull("expression", () => new ExpressionSetFieldDefinitions<BsonDocument, BsonDocument>(null));
        }

        [Fact]
        public void PipelineStageDefinition_state()
        {
            AssertSweep(typeof(IRenderedPipelineStageDefinition));
            ElementState(Property(typeof(IRenderedPipelineStageDefinition), nameof(IRenderedPipelineStageDefinition.Documents))).Should().Be(NullabilityState.NotNull);
            AssertSweep(typeof(RenderedPipelineStageDefinition<>));
            ElementState(Param(Constructor(typeof(RenderedPipelineStageDefinition<BsonDocument>), typeof(string), typeof(IEnumerable<BsonDocument>), typeof(IBsonSerializer<BsonDocument>)), 1)).Should().Be(NullabilityState.NotNull);
            ElementState(Property(typeof(RenderedPipelineStageDefinition<BsonDocument>), nameof(RenderedPipelineStageDefinition<BsonDocument>.Documents))).Should().Be(NullabilityState.NotNull);

            AssertSweep(typeof(IPipelineStageDefinition), "Render(inputSerializer,serializerRegistry,translationOptions).translationOptions");
            AssertSweep(typeof(PipelineStageDefinition<,>), __nullInNullOutDocumentAndJson.Concat(new[] { "ToString(inputSerializer,serializerRegistry,translationOptions).translationOptions" }).ToArray());
            AssertConversionAttributes(typeof(PipelineStageDefinition<,>), "document", "json");
            AssertSweep(typeof(BsonDocumentPipelineStageDefinition<,>), ".ctor(document,outputSerializer).outputSerializer");
            AssertSweep(typeof(JsonPipelineStageDefinition<,>), ".ctor(json,outputSerializer).outputSerializer", "OutputSerializer");
            AssertSweep(typeof(PipelineStageDefinition<,>).Assembly.GetType("MongoDB.Driver.DelegatedPipelineStageDefinition`2"));
        }

        [Fact]
        public void PipelineStageDefinition_behavior()
        {
            PipelineStageDefinition<BsonDocument, BsonDocument> fromNullDocument = (BsonDocument)null;
            fromNullDocument.Should().BeNull();
            PipelineStageDefinition<BsonDocument, BsonDocument> fromNullJson = (string)null;
            fromNullJson.Should().BeNull();
            PipelineStageDefinition<BsonDocument, BsonDocument> fromJson = "{ $limit : 1 }";
            fromJson.OperatorName.Should().Be("$limit");
            PipelineStageDefinition<BsonDocument, BsonDocument> fromDocument = new BsonDocument("$limit", 1);
            fromDocument.Should().BeOfType<BsonDocumentPipelineStageDefinition<BsonDocument, BsonDocument>>();

            // the interface render forwards a null translationOptions; the stage falls back to the registry serializer
            IPipelineStageDefinition stage = fromDocument;
            var rendered = stage.Render(BsonDocumentSerializer.Instance, BsonSerializer.SerializerRegistry, translationOptions: null);
            rendered.Document.Should().Be(new BsonDocument("$limit", 1));
            rendered.OutputSerializer.Should().NotBeNull();
            fromDocument.ToString(BsonDocumentSerializer.Instance, BsonSerializer.SerializerRegistry, translationOptions: null).Should().Be("{ \"$limit\" : 1 }");
            new JsonPipelineStageDefinition<BsonDocument, BsonDocument>("{ $limit : 1 }").OutputSerializer.Should().BeNull();

            AssertThrowsArgumentNull("operatorName", () => new RenderedPipelineStageDefinition<BsonDocument>(null, new BsonDocument(), BsonDocumentSerializer.Instance));
            AssertThrowsArgumentNull("documents", () => new RenderedPipelineStageDefinition<BsonDocument>("$x", (IEnumerable<BsonDocument>)null, BsonDocumentSerializer.Instance));
            AssertThrowsArgumentNull("outputSerializer", () => new RenderedPipelineStageDefinition<BsonDocument>("$x", new BsonDocument(), null));
            AssertThrowsArgumentNull("document", () => new BsonDocumentPipelineStageDefinition<BsonDocument, BsonDocument>(null));
            AssertThrowsArgumentNull("json", () => new JsonPipelineStageDefinition<BsonDocument, BsonDocument>(null));
        }

        [Fact]
        public void PipelineDefinition_state()
        {
            AssertSweep(typeof(RenderedPipelineDefinition<>));
            ElementState(Param(Constructor(typeof(RenderedPipelineDefinition<BsonDocument>), typeof(IEnumerable<BsonDocument>), typeof(IBsonSerializer<BsonDocument>)), 0)).Should().Be(NullabilityState.NotNull);
            ElementState(Property(typeof(RenderedPipelineDefinition<BsonDocument>), nameof(RenderedPipelineDefinition<BsonDocument>.Documents))).Should().Be(NullabilityState.NotNull);

            AssertSweep(
                typeof(PipelineDefinition<,>),
                "OutputSerializer",
                "ToString(inputSerializer,serializerRegistry,translationOptions).translationOptions",
                "Create(stages,outputSerializer).stages",
                "Create(stages,outputSerializer).outputSerializer",
                "Create(stages,outputSerializer).return",
                "Create(stages).stages",
                "Create(stages).return",
                "op_Implicit(stages).stages",
                "op_Implicit(stages).return");
            ElementState(Property(typeof(PipelineDefinition<BsonDocument, BsonDocument>), nameof(PipelineDefinition<BsonDocument, BsonDocument>.Stages))).Should().Be(NullabilityState.NotNull);
            var creates = typeof(PipelineDefinition<BsonDocument, BsonDocument>).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "Create" || m.Name == "op_Implicit").ToList();
            creates.Should().HaveCount(9);
            foreach (var create in creates)
            {
                HasNotNullIfNotNull(create, "stages").Should().BeTrue($"{create.Name}({create.GetParameters()[0].ParameterType.Name})");
                ElementState(Param(create, 0)).Should().Be(NullabilityState.NotNull, $"{create.Name}({create.GetParameters()[0].ParameterType.Name}) elements");
            }

            AssertSweep(typeof(BsonDocumentStagePipelineDefinition<,>), ".ctor(stages,outputSerializer).outputSerializer", "OutputSerializer");
            ElementState(Property(typeof(BsonDocumentStagePipelineDefinition<BsonDocument, BsonDocument>), nameof(BsonDocumentStagePipelineDefinition<BsonDocument, BsonDocument>.Documents))).Should().Be(NullabilityState.NotNull);
            AssertSweep(typeof(PipelineStagePipelineDefinition<,>), ".ctor(stages,outputSerializer).outputSerializer", "OutputSerializer");
            AssertSweep(typeof(PipelineDefinition<,>).Assembly.GetType("MongoDB.Driver.OptimizingPipelineDefinition`2"), "OutputSerializer");
        }

        [Fact]
        public void PipelineDefinition_behavior()
        {
            PipelineDefinition<BsonDocument, BsonDocument>.Create((IEnumerable<IPipelineStageDefinition>)null).Should().BeNull();
            PipelineDefinition<BsonDocument, BsonDocument>.Create((IEnumerable<BsonDocument>)null).Should().BeNull();
            PipelineDefinition<BsonDocument, BsonDocument>.Create((IEnumerable<string>)null).Should().BeNull();
            PipelineDefinition<BsonDocument, BsonDocument>.Create((BsonDocument[])null).Should().BeNull();
            PipelineDefinition<BsonDocument, BsonDocument>.Create((string[])null).Should().BeNull();
            PipelineDefinition<BsonDocument, BsonDocument> fromNullStageArray = (IPipelineStageDefinition[])null;
            fromNullStageArray.Should().BeNull();
            PipelineDefinition<BsonDocument, BsonDocument> fromNullStageList = (List<IPipelineStageDefinition>)null;
            fromNullStageList.Should().BeNull();
            PipelineDefinition<BsonDocument, BsonDocument> fromNullDocumentArray = (BsonDocument[])null;
            fromNullDocumentArray.Should().BeNull();
            PipelineDefinition<BsonDocument, BsonDocument> fromNullDocumentList = (List<BsonDocument>)null;
            fromNullDocumentList.Should().BeNull();

            var args = BsonDocumentArgs();
            var limit = new BsonDocument("$limit", 1);
            PipelineDefinition<BsonDocument, BsonDocument>.Create("{ $limit : 1 }").Render(args).Documents.Should().Equal(limit);
            PipelineDefinition<BsonDocument, BsonDocument>.Create(new[] { "{ $limit : 1 }" }).Render(args).Documents.Should().Equal(limit);
            PipelineDefinition<BsonDocument, BsonDocument>.Create(limit).Render(args).Documents.Should().Equal(limit);
            PipelineDefinition<BsonDocument, BsonDocument> fromDocumentArray = new[] { limit };
            fromDocumentArray.Should().BeOfType<BsonDocumentStagePipelineDefinition<BsonDocument, BsonDocument>>();
            PipelineDefinition<BsonDocument, BsonDocument> fromDocumentList = new List<BsonDocument> { limit };
            fromDocumentList.Should().BeOfType<BsonDocumentStagePipelineDefinition<BsonDocument, BsonDocument>>();
            PipelineDefinition<BsonDocument, BsonDocument> fromStageArray = new IPipelineStageDefinition[] { new BsonDocumentPipelineStageDefinition<BsonDocument, BsonDocument>(limit) };
            fromStageArray.Should().BeOfType<PipelineStagePipelineDefinition<BsonDocument, BsonDocument>>();
            PipelineDefinition<BsonDocument, BsonDocument> fromStageList = new List<IPipelineStageDefinition> { new BsonDocumentPipelineStageDefinition<BsonDocument, BsonDocument>(limit) };
            fromStageList.Should().BeOfType<PipelineStagePipelineDefinition<BsonDocument, BsonDocument>>();

            // the optional output serializer is returned as is (row 77); render falls back to the registry
            var bsonDocumentStages = new BsonDocumentStagePipelineDefinition<BsonDocument, BsonDocument>(new[] { limit });
            bsonDocumentStages.OutputSerializer.Should().BeNull();
            bsonDocumentStages.Render(args).OutputSerializer.Should().NotBeNull();
            var pipelineStages = new PipelineStagePipelineDefinition<BsonDocument, BsonDocument>(new IPipelineStageDefinition[] { new BsonDocumentPipelineStageDefinition<BsonDocument, BsonDocument>(limit) });
            pipelineStages.OutputSerializer.Should().BeNull();
            pipelineStages.Render(args).OutputSerializer.Should().NotBeNull();
            AggregateFacet.Create("f", fromDocumentArray).OutputSerializer.Should().BeNull();
            pipelineStages.ToString(BsonDocumentSerializer.Instance, BsonSerializer.SerializerRegistry, translationOptions: null).Should().Be("[{ \"$limit\" : 1 }]");

            AssertThrowsArgumentNull("documents", () => new RenderedPipelineDefinition<BsonDocument>(null, BsonDocumentSerializer.Instance));
            AssertThrowsArgumentNull("outputSerializer", () => new RenderedPipelineDefinition<BsonDocument>(new BsonDocument[0], null));
            AssertThrowsArgumentNull("stages", () => new BsonDocumentStagePipelineDefinition<BsonDocument, BsonDocument>(null));
            AssertThrowsArgumentNull("stages", () => new PipelineStagePipelineDefinition<BsonDocument, BsonDocument>(null));
            Record.Exception(() => new PipelineStagePipelineDefinition<BsonDocument, BsonDocument>(new IPipelineStageDefinition[] { null })).Should().BeOfType<NullReferenceException>();
        }

        [Fact]
        public void WriteModel_FromCore_passes_a_wrapped_object_to_the_guarded_object_definitions()
        {
            // consumer of the now-annotated ObjectFilterDefinition/ObjectUpdateDefinition constructors (WriteModel.cs pass-through `!`)
            var obj = new BsonDocument("x", 1);
            var filter = new BsonDocumentWrapper(new Doc { Name = "a" });
            var deleteOne = (DeleteOneModel<BsonDocument>)WriteModel<BsonDocument>.FromCore(new DeleteRequest(filter) { Limit = 1 });
            deleteOne.Filter.Should().BeOfType<ObjectFilterDefinition<BsonDocument>>();
            var update = new BsonDocumentWrapper(new Dictionary<string, object> { ["$set"] = new Dictionary<string, object> { ["x"] = 2 } });
            var updateOne = (UpdateOneModel<BsonDocument>)WriteModel<BsonDocument>.FromCore(new UpdateRequest(UpdateType.Update, obj, update));
            updateOne.Update.Should().BeOfType<ObjectUpdateDefinition<BsonDocument>>();

            // a wrapper around null still reaches the guarded constructor, as before
            AssertThrowsArgumentNull("obj", () => WriteModel<BsonDocument>.FromCore(new DeleteRequest(new BsonDocumentWrapper(null)) { Limit = 1 }));
            // the update path (UnwrapUpdate): only UpdateType.Unknown with IsMulti reaches it (other paths materialize the wrapper and throw InvalidOperationException first)
            AssertThrowsArgumentNull("obj", () => WriteModel<BsonDocument>.FromCore(new UpdateRequest(UpdateType.Unknown, obj, new BsonDocumentWrapper(null)) { IsMulti = true }));
        }

        // ---- Task 3: Builders entry point and the sort, index-keys and set-fields builders ----

        private static bool IsObjectSelector(Type type) =>
            type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Expression<>) &&
            type.GetGenericArguments()[0] is var func && func.IsGenericType && func.GetGenericTypeDefinition() == typeof(Func<,>) &&
            func.GetGenericArguments()[1] == typeof(object);

        // Every public Expression<Func<TDocument, object>> parameter declared on the type is a non-null expression whose
        // selector result is object? (decision row 89: only the member path is rendered, the value is never evaluated).
        // `object` is not a type parameter, so its state is assertable. Returns the number of selectors checked.
        private static int AssertObjectSelectors(Type type)
        {
            var count = 0;
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                foreach (var parameter in method.GetParameters().Where(p => IsObjectSelector(p.ParameterType)))
                {
                    var info = __context.Create(parameter);
                    info.ReadState.Should().Be(NullabilityState.NotNull, $"{type.Name}.{method.Name} {parameter.Name}");
                    info.GenericTypeArguments[0].GenericTypeArguments[1].ReadState.Should().Be(NullabilityState.Nullable, $"{type.Name}.{method.Name} {parameter.Name} selector result");
                    count++;
                }
            }
            return count;
        }

        private static Type DriverType(string name) => typeof(Builders<>).Assembly.GetType("MongoDB.Driver." + name, throwOnError: true);

        [Fact]
        public void Builders_properties_are_non_null()
        {
            AssertTypedSweep(typeof(Builders<>));
            Builders<BsonDocument>.Filter.Should().NotBeNull();
            Builders<BsonDocument>.IndexKeys.Should().NotBeNull();
            Builders<BsonDocument>.Projection.Should().NotBeNull();
            Builders<BsonDocument>.SetFields.Should().NotBeNull();
            Builders<BsonDocument>.Sort.Should().NotBeNull();
            Builders<BsonDocument>.Update.Should().NotBeNull();
            Builders<BsonDocument>.SearchFacet.Should().NotBeNull();
            Builders<BsonDocument>.SearchPath.Should().NotBeNull();
            Builders<BsonDocument>.SearchScore.Should().NotBeNull();
            Builders<BsonDocument>.SearchScoreFunction.Should().NotBeNull();
            Builders<BsonDocument>.Search.Should().NotBeNull();
            Builders<BsonDocument>.SearchSpan.Should().NotBeNull();
        }

        [Fact]
        public void SortDefinitionBuilder_state()
        {
            AssertTypedSweep(typeof(SortDefinitionExtensions));
            AssertTypedSweep(typeof(SortDefinitionBuilder<>));
            AssertObjectSelectors(typeof(SortDefinitionExtensions)).Should().Be(2);
            AssertObjectSelectors(typeof(SortDefinitionBuilder<>)).Should().Be(2);
            ElementState(Param(Method(typeof(SortDefinitionBuilder<BsonDocument>), "Combine", typeof(SortDefinition<BsonDocument>[])), 0)).Should().Be(NullabilityState.NotNull);
            ElementState(Param(Method(typeof(SortDefinitionBuilder<BsonDocument>), "Combine", typeof(IEnumerable<SortDefinition<BsonDocument>>)), 0)).Should().Be(NullabilityState.NotNull);
            AssertTypedSweep(DriverType("CombinedSortDefinition`1"));
            AssertTypedSweep(DriverType("DirectionalSortDefinition`1"));
            AssertTypedSweep(DriverType("ValueDirectionalSortDefinition`1"));
        }

        [Fact]
        public void SortDefinitionBuilder_behavior()
        {
            var args = BsonDocumentArgs();
            var sort = Builders<BsonDocument>.Sort;
            sort.Ascending("a").Descending("b").MetaTextScore("s").Render(args).Should().Be(BsonDocument.Parse("{ a : 1, b : -1, s : { $meta : 'textScore' } }"));
            Builders<Doc>.Sort.Ascending(x => x.Name).Descending(x => x.Values).Render(DocArgs()).Should().Be(BsonDocument.Parse("{ n : 1, Values : -1 }"));
            sort.Combine().Render(args).Should().Be(new BsonDocument());
            sort.Combine(Enumerable.Empty<SortDefinition<BsonDocument>>()).Render(args).Should().Be(new BsonDocument());

            // a null receiver or element is stored and dereferenced at render
            var fromNullReceiver = ((SortDefinition<BsonDocument>)null).Ascending("a");
            Record.Exception(() => fromNullReceiver.Render(args)).Should().BeOfType<NullReferenceException>();
            var withNullElement = sort.Combine(sort.Ascending("a"), null);
            Record.Exception(() => withNullElement.Render(args)).Should().BeOfType<NullReferenceException>();

            AssertThrowsArgumentNull("sorts", () => sort.Combine((SortDefinition<BsonDocument>[])null));
            AssertThrowsArgumentNull("sorts", () => sort.Combine((IEnumerable<SortDefinition<BsonDocument>>)null));
            AssertThrowsArgumentNull("field", () => sort.Ascending((FieldDefinition<BsonDocument>)null));
            AssertThrowsArgumentNull("field", () => sort.Descending((FieldDefinition<BsonDocument>)null));
            AssertThrowsArgumentNull("expression", () => sort.Ascending((Expression<Func<BsonDocument, object>>)null));
            AssertThrowsArgumentNull("expression", () => sort.Descending((Expression<Func<BsonDocument, object>>)null));
            AssertThrowsArgumentNull("name", () => sort.MetaTextScore(null));
        }

        [Fact]
        public void IndexKeysDefinitionBuilder_state()
        {
            AssertTypedSweep(typeof(IndexKeysDefinitionExtensions));
            AssertTypedSweep(typeof(IndexKeysDefinitionBuilder<>), "Wildcard(FieldDefinition`1).field");
            AssertObjectSelectors(typeof(IndexKeysDefinitionExtensions)).Should().Be(6);
            AssertObjectSelectors(typeof(IndexKeysDefinitionBuilder<>)).Should().Be(7);
            ElementState(Param(Method(typeof(IndexKeysDefinitionBuilder<BsonDocument>), "Combine", typeof(IndexKeysDefinition<BsonDocument>[])), 0)).Should().Be(NullabilityState.NotNull);
            ElementState(Param(Method(typeof(IndexKeysDefinitionBuilder<BsonDocument>), "Combine", typeof(IEnumerable<IndexKeysDefinition<BsonDocument>>)), 0)).Should().Be(NullabilityState.NotNull);
            AssertTypedSweep(DriverType("CombinedIndexKeysDefinition`1"));
            AssertTypedSweep(DriverType("DirectionalIndexKeyDefinition`1"));
            AssertTypedSweep(DriverType("SimpleIndexKeyDefinition`1"));
            AssertTypedSweep(DriverType("WildcardIndexKeyDefinition`1"), ".ctor(FieldDefinition`1).field");
        }

        [Fact]
        public void IndexKeysDefinitionBuilder_behavior()
        {
            var args = BsonDocumentArgs();
            var keys = Builders<BsonDocument>.IndexKeys;
            keys.Wildcard().Render(args).Should().Be(new BsonDocument("$**", 1));
            keys.Wildcard((FieldDefinition<BsonDocument>)null).Render(args).Should().Be(new BsonDocument("$**", 1));
            keys.Wildcard("a").Render(args).Should().Be(new BsonDocument("a.$**", 1));
            Builders<Doc>.IndexKeys.Wildcard(x => x.Name).Render(DocArgs()).Should().Be(new BsonDocument("n.$**", 1));
            keys.Ascending("a").Descending("b").Geo2D("c").Geo2DSphere("d").Hashed("e").Text("f").Render(args)
                .Should().Be(BsonDocument.Parse("{ a : 1, b : -1, c : '2d', d : '2dsphere', e : 'hashed', f : 'text' }"));
            Builders<Doc>.IndexKeys.Ascending(x => x.Name).Text(x => x.Values).Render(DocArgs()).Should().Be(BsonDocument.Parse("{ n : 1, Values : 'text' }"));
            keys.Combine().Render(args).Should().Be(new BsonDocument());
            keys.Combine(Enumerable.Empty<IndexKeysDefinition<BsonDocument>>()).Render(args).Should().Be(new BsonDocument());

            // a null receiver or element is stored and dereferenced at render
            var fromNullReceiver = ((IndexKeysDefinition<BsonDocument>)null).Ascending("a");
            Record.Exception(() => fromNullReceiver.Render(args)).Should().BeOfType<NullReferenceException>();
            var withNullElement = keys.Combine(keys.Ascending("a"), null);
            Record.Exception(() => withNullElement.Render(args)).Should().BeOfType<NullReferenceException>();

            AssertThrowsArgumentNull("keys", () => keys.Combine((IndexKeysDefinition<BsonDocument>[])null));
            AssertThrowsArgumentNull("keys", () => keys.Combine((IEnumerable<IndexKeysDefinition<BsonDocument>>)null));
            AssertThrowsArgumentNull("field", () => keys.Ascending((FieldDefinition<BsonDocument>)null));
            AssertThrowsArgumentNull("field", () => keys.Hashed((FieldDefinition<BsonDocument>)null));
            AssertThrowsArgumentNull("expression", () => keys.Text((Expression<Func<BsonDocument, object>>)null));
            AssertThrowsArgumentNull("expression", () => keys.Wildcard((Expression<Func<BsonDocument, object>>)null));
        }

        [Fact]
        public void SetFieldDefinitionsBuilder_state_and_behavior()
        {
            AssertTypedSweep(typeof(SetFieldDefinitionsBuilder<>));
            AssertTypedSweep(typeof(ListSetFieldDefinitionsExtensions));

            var args = BsonDocumentArgs();
            Builders<BsonDocument>.SetFields.Set("a", 1).Set("b", (string)null).Render(args).Should().Be(BsonDocument.Parse("{ a : 1, b : null }"));
            Builders<Doc>.SetFields.Set(x => x.Name, null).Render(DocArgs()).Should().Be(new BsonDocument("n", BsonNull.Value));

            // the receiver is dereferenced immediately
            Record.Exception(() => ((ListSetFieldDefinitions<BsonDocument>)null).Set("a", 1)).Should().BeOfType<NullReferenceException>();
            AssertThrowsArgumentNull("field", () => Builders<BsonDocument>.SetFields.Set((FieldDefinition<BsonDocument, int>)null, 1));
            AssertThrowsArgumentNull("expression", () => Builders<BsonDocument>.SetFields.Set((Expression<Func<BsonDocument, int>>)null, 1));
        }

        // ---- Task 4: filter definition builder ----

        private static bool IsSelector(Type type, Func<Type, bool> isResult) =>
            type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Expression<>) &&
            type.GetGenericArguments()[0] is var func && func.IsGenericType && func.GetGenericTypeDefinition() == typeof(Func<,>) &&
            isResult(func.GetGenericArguments()[1]);

        // Every public selector parameter whose result type matches is a non-null expression with a nullable result
        // (decision U2: fixed reference result types, like the object? selectors of row 89). Returns the count.
        private static int AssertNullableResultSelectors(Type type, Func<Type, bool> isResult)
        {
            var count = 0;
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                foreach (var parameter in method.GetParameters().Where(p => IsSelector(p.ParameterType, isResult)))
                {
                    var info = __context.Create(parameter);
                    info.ReadState.Should().Be(NullabilityState.NotNull, $"{type.Name}.{method.Name} {parameter.Name}");
                    info.GenericTypeArguments[0].GenericTypeArguments[1].ReadState.Should().Be(NullabilityState.Nullable, $"{type.Name}.{method.Name} {parameter.Name} selector result");
                    count++;
                }
            }
            return count;
        }

        private static bool IsEnumerable(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>);

        // Walks the nested type arguments and array elements of every public parameter and return declared on the type
        // (AssertTypedSweep covers the top level): every nested node that is neither a value type nor a bare type
        // parameter must be NotNull, except the result of an Expression<Func<..., TResult>> selector, which must be
        // Nullable (decisions U1/U2). This pins, for example, the string type argument of FieldDefinition<TDocument, string>
        // and the element type of IEnumerable<string>? selector results. Returns the number of NotNull nodes checked.
        private static int AssertNestedTypeArguments(Type type)
        {
            var count = 0;

            void Children(string where, NullabilityInfo node, bool isSelectorFunc)
            {
                if (node.ElementType != null)
                {
                    Node($"{where}[]", node.ElementType, selectorResult: false, isSelectorFunc: false);
                }

                var isExpression = node.Type.IsGenericType && node.Type.GetGenericTypeDefinition() == typeof(Expression<>);
                var arguments = node.GenericTypeArguments;
                for (var i = 0; i < arguments.Length; i++)
                {
                    var childIsSelectorFunc = isExpression && arguments[i].Type.IsGenericType && arguments[i].Type.GetGenericTypeDefinition() == typeof(Func<,>);
                    Node($"{where}<{i}>", arguments[i], selectorResult: isSelectorFunc && i == arguments.Length - 1, childIsSelectorFunc);
                }
            }

            void Node(string where, NullabilityInfo node, bool selectorResult, bool isSelectorFunc)
            {
                if (!node.Type.IsGenericParameter && !node.Type.IsValueType)
                {
                    node.ReadState.Should().Be(selectorResult ? NullabilityState.Nullable : NullabilityState.NotNull, where);
                    if (!selectorResult)
                    {
                        count++;
                    }
                }
                Children(where, node, isSelectorFunc);
            }

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                var name = $"{type.Name}.{method.Name}({string.Join(",", method.GetParameters().Select(p => p.ParameterType.Name))})";
                foreach (var parameter in method.GetParameters())
                {
                    Children($"{name}.{parameter.Name}", __context.Create(parameter), isSelectorFunc: false);
                }
                if (method.ReturnType != typeof(void))
                {
                    Children($"{name}.return", __context.Create(method.ReturnParameter), isSelectorFunc: false);
                }
            }
            return count;
        }

        [Fact]
        public void FilterDefinitionBuilder_state()
        {
            var type = typeof(FilterDefinitionBuilder<>);
            AssertTypedSweep(type, "Text(String,TextSearchOptions).options", "Text(String,String).language");
            AssertObjectSelectors(type).Should().Be(24);
            AssertNullableResultSelectors(type, t => t == typeof(string)).Should().Be(8);
            AssertNullableResultSelectors(type, IsEnumerable).Should().Be(15);
            // nested type arguments: the string/IEnumerable<string> argument of the typed twins (row 115), the string element of the
            // IEnumerable<string>? selector results, the Func of every selector and the reference elements of the shells are NotNull
            AssertNestedTypeArguments(type).Should().Be(NestedFilterCount);

            // params/IEnumerable shells are non-null with non-null elements (And/Or render each filter, StringIn/StringNin each value)
            var elementChecks = 0;
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                foreach (var parameter in method.GetParameters())
                {
                    var parameterType = parameter.ParameterType;
                    var elementType = parameterType.IsArray ? parameterType.GetElementType() : IsEnumerable(parameterType) ? parameterType.GetGenericArguments()[0] : null;
                    if (elementType != null && !elementType.IsGenericParameter && !elementType.IsValueType)
                    {
                        ElementState(__context.Create(parameter)).Should().Be(NullabilityState.NotNull, $"{method.Name} {parameter.Name} elements");
                        elementChecks++;
                    }
                }
            }
            elementChecks.Should().Be(20); // And x2, Or x2, StringIn/StringNin x8, AnyStringIn/AnyStringNin x8

            foreach (var name in new[]
            {
                "AndFilterDefinition`1", "ArrayOperatorFilterDefinition`2", "ElementMatchFilterDefinition`2", "GeometryOperatorFilterDefinition`2",
                "NearFilterDefinition`2", "NotFilterDefinition`1", "OperatorFilterDefinition`1", "OperatorFilterDefinition`2", "OrFilterDefinition`1",
                "SimpleFilterDefinition`1", "SimpleFilterDefinition`2", "SingleItemAsArrayOperatorFilterDefinition`2",
                "ArrayAsSingleItemOperatorFilterDefinition`2", "ArrayAsSingleItemSimpleFilterDefinition`2", "ArrayIndexExistsFilterDefinition`1",
                "StringInOrNinFilterDefinition`2", "StringArrayFieldInOrNinFilterDefinition`1", "StringFieldInOrNinFilterDefinition`1",
                "UInt32GreaterThanFilterDefinition`1", "UInt32LessThanFilterDefinition`1", "UInt64GreaterThanFilterDefinition`1",
                "UInt64LessThanFilterDefinition`1", "EncStrFilterDefinition`1"
            })
            {
                AssertTypedSweep(DriverType(name));
            }
            AssertTypedSweep(DriverType("DocumentOfTypeFilterDefinition`2"), ".ctor(FilterDefinition`1).derivedDocumentFilter");
            AssertTypedSweep(DriverType("FieldOfTypeFilterDefinition`3"), ".ctor(FieldDefinition`2,FilterDefinition`1).derivedFieldFilter");
            var elementMatchField = DriverType("ElementMatchFilterDefinition`2").GetField("_field", BindingFlags.NonPublic | BindingFlags.Instance);
            __context.Create(elementMatchField).ReadState.Should().Be(NullabilityState.Nullable); // null for the implied-element form
        }

        [Fact]
        public void FilterDefinitionBuilder_values_and_selectors_behavior()
        {
            var args = DocArgs();
            var filter = Builders<Doc>.Filter;
            filter.Eq(x => x.Name, null).Render(args).Should().Be(new BsonDocument("n", BsonNull.Value));
            filter.Ne(x => x.Name, null).Render(args).Should().Be(BsonDocument.Parse("{ n : { $ne : null } }"));
            filter.Exists(x => x.Name).Render(args).Should().Be(BsonDocument.Parse("{ n : { $exists : true } }"));
            filter.StringIn(x => x.Name, "a").Render(args).Should().Be(BsonDocument.Parse("{ n : { $in : ['a'] } }"));
            filter.AnyEq(x => x.Values, 1).Render(args).Should().Be(BsonDocument.Parse("{ Values : 1 }"));
            filter.In(x => x.Name, new[] { "a", null }).Render(args).Should().Be(BsonDocument.Parse("{ n : { $in : ['a', null] } }"));
            filter.Empty.Render(args).Should().Be(new BsonDocument());

            // the expression selectors are guarded by ExpressionFieldDefinition
            AssertThrowsArgumentNull("expression", () => filter.Exists((Expression<Func<Doc, object>>)null));
            AssertThrowsArgumentNull("expression", () => filter.StringIn((Expression<Func<Doc, string>>)null, "a"));
            AssertThrowsArgumentNull("expression", () => filter.EncStrContains((Expression<Func<Doc, string>>)null, "a"));
            AssertThrowsArgumentNull("expression", () => filter.AnyEq((Expression<Func<Doc, IEnumerable<int>>>)null, 1));
            AssertThrowsArgumentNull("expression", () => filter.AnyStringIn((Expression<Func<Doc, IEnumerable<string>>>)null, "a"));
            AssertThrowsArgumentNull("expression", () => filter.Eq((Expression<Func<Doc, string>>)null, "a"));
            AssertThrowsArgumentNull("field", () => filter.Eq((FieldDefinition<Doc, string>)null, "a"));
            AssertThrowsArgumentNull("field", () => filter.Exists((FieldDefinition<Doc>)null));

            // In/Nin guard the values; All/AnyIn/AnyNin store them and enumerate at render
            AssertThrowsArgumentNull("values", () => filter.In(x => x.Name, null));
            AssertThrowsArgumentNull("values", () => filter.Nin("n", (IEnumerable<string>)null));
            var allWithNullValues = filter.All("Values", (IEnumerable<int>)null);
            Record.Exception(() => allWithNullValues.Render(args)).Should().BeOfType<NullReferenceException>();
            var anyInWithNullValues = filter.AnyIn("Values", (IEnumerable<int>)null);
            Record.Exception(() => anyInWithNullValues.Render(args)).Should().BeOfType<NullReferenceException>();

            // geo arguments are guarded or dereferenced
            AssertThrowsArgumentNull("geometry", () => filter.GeoWithin<MongoDB.Driver.GeoJsonObjectModel.GeoJson2DCoordinates>("loc", null));
            AssertThrowsArgumentNull("point", () => filter.Near<MongoDB.Driver.GeoJsonObjectModel.GeoJson2DCoordinates>("loc", null));
            Record.Exception(() => filter.GeoWithinPolygon("loc", null)).Should().BeOfType<NullReferenceException>();
            filter.Near("loc", 1, 2, maxDistance: 10).Render(args).Should().Be(BsonDocument.Parse("{ loc : { $near : [1.0, 2.0], $maxDistance : 10.0 } }"));
            filter.NearSphere("loc", 1, 2, minDistance: 3).Render(args).Should().Be(BsonDocument.Parse("{ loc : { $nearSphere : [1.0, 2.0], $minDistance : 3.0 } }"));
            filter.Near("loc", 1, 2).Render(args).Should().Be(BsonDocument.Parse("{ loc : { $near : [1.0, 2.0] } }"));

            // BsonValue arguments reach BsonDocument.Add, which rejects null (immediately or at render)
            AssertThrowsArgumentNull("value", () => filter.JsonSchema(null));
            var regexWithNull = filter.Regex(x => x.Name, null);
            AssertThrowsArgumentNull("value", () => regexWithNull.Render(args));
            var typeWithNull = filter.Type("n", (string)null);
            AssertThrowsArgumentNull("value", () => typeWithNull.Render(args));
            AssertThrowsArgumentNull("value", () => filter.EncStrContains("n", null));
        }

        [Fact]
        public void FilterDefinitionBuilder_text_of_type_and_combinators_behavior()
        {
            var args = BsonDocumentArgs();
            var filter = Builders<BsonDocument>.Filter;

            // Text: options default to null and a null language is omitted
            filter.Text("coffee").Render(args).Should().Be(BsonDocument.Parse("{ $text : { $search : 'coffee' } }"));
            filter.Text("coffee", (TextSearchOptions)null).Render(args).Should().Be(BsonDocument.Parse("{ $text : { $search : 'coffee' } }"));
            filter.Text("coffee", (string)null).Render(args).Should().Be(BsonDocument.Parse("{ $text : { $search : 'coffee' } }"));
            filter.Text("coffee", "en").Render(args).Should().Be(BsonDocument.Parse("{ $text : { $search : 'coffee', $language : 'en' } }"));
            filter.Text("coffee", new TextSearchOptions { CaseSensitive = true, DiacriticSensitive = false }).Render(args)
                .Should().Be(BsonDocument.Parse("{ $text : { $search : 'coffee', $caseSensitive : true, $diacriticSensitive : false } }"));
            AssertThrowsArgumentNull("value", () => filter.Text(null));

            // OfType without a derived filter; the derived-filter overloads guard
            filter.OfType<BsonDocument>().Render(args).Should().Be(new BsonDocument());
            AssertThrowsArgumentNull("derivedDocumentFilter", () => filter.OfType<BsonDocument>((FilterDefinition<BsonDocument>)null));
            AssertThrowsArgumentNull("derivedDocumentFilter", () => filter.OfType<BsonDocument>((Expression<Func<BsonDocument, bool>>)null));
            AssertThrowsArgumentNull("field", () => filter.OfType<object, string>((FieldDefinition<BsonDocument, object>)null));
            AssertThrowsArgumentNull("derivedFieldFilter", () => filter.OfType<object, string>("x", (FilterDefinition<string>)null));
            // a field whose serializer cannot be resolved (FieldSerializer null) throws NullReferenceException from GetDiscriminatorConvention, as before
            var ofTypeOnUnresolvedField = filter.OfType<object, string>("x");
            Record.Exception(() => ofTypeOnUnresolvedField.Render(args)).Should().BeOfType<NullReferenceException>();

            // And/Or: the shells are guarded, the elements are dereferenced at render; Not guards
            var f = filter.Eq("a", 1);
            filter.And(f, filter.Eq("b", 2)).Render(args).Should().Be(BsonDocument.Parse("{ a : 1, b : 2 }"));
            var andWithNull = filter.And(f, null);
            Record.Exception(() => andWithNull.Render(args)).Should().BeOfType<NullReferenceException>();
            var orWithNull = filter.Or(new List<FilterDefinition<BsonDocument>> { f, null });
            Record.Exception(() => orWithNull.Render(args)).Should().BeOfType<NullReferenceException>();
            AssertThrowsArgumentNull("filters", () => filter.And((FilterDefinition<BsonDocument>[])null));
            AssertThrowsArgumentNull("filters", () => filter.Or((IEnumerable<FilterDefinition<BsonDocument>>)null));
            AssertThrowsArgumentNull("filter", () => filter.Not(null));

            // ElemMatch: a field without a resolvable serializer falls back to the registry; a null filter fails at render
            filter.ElemMatch<BsonDocument>("a", "{ b : 1 }").Render(args).Should().Be(BsonDocument.Parse("{ a : { $elemMatch : { b : 1 } } }"));
            var elemMatchWithNullFilter = filter.ElemMatch("a", (FilterDefinition<BsonDocument>)null);
            Record.Exception(() => elemMatchWithNullFilter.Render(args)).Should().BeOfType<NullReferenceException>();
            var arrayArgs = new RenderArgs<int[]>(new ArraySerializer<int>(), BsonSerializer.SerializerRegistry);
            var impliedElemMatchWithNullFilter = Builders<int[]>.Filter.ElemMatch((FilterDefinition<int>)null);
            Record.Exception(() => impliedElemMatchWithNullFilter.Render(arrayArgs)).Should().BeOfType<NullReferenceException>();
        }

        [Fact]
        public void FilterDefinitionBuilder_StringIn_null_elements_throw_at_render()
        {
            // extends the 1j pin (a null string value): a null element takes the same BsonString conversion (decision U4: unchanged)
            var args = BsonDocumentArgs();
            var filter = Builders<BsonDocument>.Filter;
            var stringInWithNullElement = filter.StringIn("f", "a", null);
            AssertThrowsArgumentNull("value", () => stringInWithNullElement.Render(args));
            var stringNinWithNullString = filter.StringNin("f", new StringOrRegularExpression((string)null));
            AssertThrowsArgumentNull("value", () => stringNinWithNullString.Render(args));
            var anyStringInWithNullElement = filter.AnyStringIn("f", new StringOrRegularExpression[] { null });
            AssertThrowsArgumentNull("value", () => anyStringInWithNullElement.Render(args));
            // a null regular expression reaches BsonRegularExpressionSerializer, which rejects it (unchanged)
            var stringInWithNullRegularExpression = filter.StringIn("f", new StringOrRegularExpression((BsonRegularExpression)null));
            Record.Exception(() => stringInWithNullRegularExpression.Render(args)).Should().BeOfType<BsonSerializationException>();
            AssertThrowsArgumentNull("values", () => filter.StringIn("f", (IEnumerable<StringOrRegularExpression>)null));
            AssertThrowsArgumentNull("values", () => filter.AnyStringNin("f", (StringOrRegularExpression[])null));
        }

        // ---- Task 5: update definition builder ----

        private const int NestedFilterCount = 110; // counted at Task 4 HEAD (76cb27e454), unchanged
        private const int NestedUpdateExtensionsCount = 23; // 22 selector Funcs + the PullFilter predicate Func
        private const int NestedUpdateBuilderCount = 25; // the same 23 + the two Combine elements

        [Fact]
        public void UpdateDefinitionBuilder_state()
        {
            var extensions = typeof(UpdateDefinitionExtensions);
            AssertTypedSweep(extensions,
                "PushEach(UpdateDefinition`1,FieldDefinition`1,IEnumerable`1,Nullable`1,Nullable`1,SortDefinition`1).sort",
                "PushEach(UpdateDefinition`1,Expression`1,IEnumerable`1,Nullable`1,Nullable`1,SortDefinition`1).sort");
            AssertObjectSelectors(extensions).Should().Be(5);
            AssertNullableResultSelectors(extensions, IsEnumerable).Should().Be(8);
            AssertNestedTypeArguments(extensions).Should().Be(NestedUpdateExtensionsCount);

            var builder = typeof(UpdateDefinitionBuilder<>);
            AssertTypedSweep(builder,
                "PushEach(FieldDefinition`1,IEnumerable`1,Nullable`1,Nullable`1,SortDefinition`1).sort",
                "PushEach(Expression`1,IEnumerable`1,Nullable`1,Nullable`1,SortDefinition`1).sort");
            AssertObjectSelectors(builder).Should().Be(5);
            AssertNullableResultSelectors(builder, IsEnumerable).Should().Be(8);
            AssertNestedTypeArguments(builder).Should().Be(NestedUpdateBuilderCount);
            // the Combine shells are non-null with non-null elements (each update is rendered)
            ElementState(Param(Method(typeof(UpdateDefinitionBuilder<BsonDocument>), "Combine", typeof(UpdateDefinition<BsonDocument>[])), 0)).Should().Be(NullabilityState.NotNull);
            ElementState(Param(Method(typeof(UpdateDefinitionBuilder<BsonDocument>), "Combine", typeof(IEnumerable<UpdateDefinition<BsonDocument>>)), 0)).Should().Be(NullabilityState.NotNull);

            foreach (var name in new[]
            {
                "AddToSetUpdateDefinition`2", "CombinedUpdateDefinition`1", "BitwiseOperatorUpdateDefinition`2", "OperatorUpdateDefinition`1",
                "OperatorUpdateDefinition`2", "ArrayItemOperatorUpdateDefinition`2", "PullUpdateDefinition`2", "ArrayFieldSerializerHelper"
            })
            {
                AssertTypedSweep(DriverType(name));
            }
            AssertTypedSweep(DriverType("PushUpdateDefinition`2"), ".ctor(FieldDefinition`1,IEnumerable`1,Nullable`1,Nullable`1,SortDefinition`1).sort");

            // PullUpdateDefinition stores either a filter or values (one constructor each); PushUpdateDefinition's sort is optional
            const BindingFlags fieldFlags = BindingFlags.NonPublic | BindingFlags.Instance;
            var pull = DriverType("PullUpdateDefinition`2");
            __context.Create(pull.GetField("_filter", fieldFlags)).ReadState.Should().Be(NullabilityState.Nullable);
            __context.Create(pull.GetField("_values", fieldFlags)).ReadState.Should().Be(NullabilityState.Nullable);
            __context.Create(pull.GetField("_field", fieldFlags)).ReadState.Should().Be(NullabilityState.NotNull);
            var push = DriverType("PushUpdateDefinition`2");
            __context.Create(push.GetField("_sort", fieldFlags)).ReadState.Should().Be(NullabilityState.Nullable);
            __context.Create(push.GetField("_values", fieldFlags)).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void UpdateDefinitionBuilder_values_and_selectors_behavior()
        {
            var docArgs = DocArgs();
            var update = Builders<Doc>.Update;

            // value parameters are bare TField/TItem: a null value renders BSON null
            update.Set(x => x.Name, null).Render(docArgs).Should().Be(BsonDocument.Parse("{ $set : { n : null } }"));
            Builders<BsonDocument>.Update.Set("n", (string)null).Render(BsonDocumentArgs()).Should().Be(BsonDocument.Parse("{ $set : { n : null } }"));
            update.SetOnInsert(x => x.Name, "a").Render(docArgs).Should().Be(BsonDocument.Parse("{ $setOnInsert : { n : 'a' } }"));
            update.Push(x => x.Values, 1).Render(docArgs).Should().Be(BsonDocument.Parse("{ $push : { Values : 1 } }"));
            update.AddToSet(x => x.Values, 1).Render(docArgs).Should().Be(BsonDocument.Parse("{ $addToSet : { Values : 1 } }"));
            update.Pull(x => x.Values, 1).Render(docArgs).Should().Be(BsonDocument.Parse("{ $pull : { Values : 1 } }"));

            // the object? selectors (U1) and IEnumerable<TItem>? selectors (U2) render member paths
            update.Unset(x => x.Name).Render(docArgs).Should().Be(BsonDocument.Parse("{ $unset : { n : 1 } }"));
            update.CurrentDate(x => x.Name).Render(docArgs).Should().Be(BsonDocument.Parse("{ $currentDate : { n : true } }"));
            update.PopFirst(x => x.Values).Render(docArgs).Should().Be(BsonDocument.Parse("{ $pop : { Values : -1 } }"));
            update.PopLast(x => x.Values).Render(docArgs).Should().Be(BsonDocument.Parse("{ $pop : { Values : 1 } }"));
            update.Rename(x => x.Name, "m").Render(docArgs).Should().Be(BsonDocument.Parse("{ $rename : { n : 'm' } }"));
            update.AddToSetEach(x => x.Values, new[] { 1, 2 }).Render(docArgs).Should().Be(BsonDocument.Parse("{ $addToSet : { Values : { $each : [1, 2] } } }"));
            update.PullAll(x => x.Values, new[] { 1 }).Render(docArgs).Should().Be(BsonDocument.Parse("{ $pullAll : { Values : [1] } }"));
            update.PullFilter(x => x.Values, v => v > 1).Render(docArgs).Should().Be(BsonDocument.Parse("{ $pull : { Values : { $gt : 1 } } }"));

            // CurrentDate: a null type renders true; an undefined enum value throws immediately
            var bsonUpdate = Builders<BsonDocument>.Update;
            var args = BsonDocumentArgs();
            bsonUpdate.CurrentDate("d", null).Render(args).Should().Be(BsonDocument.Parse("{ $currentDate : { d : true } }"));
            bsonUpdate.CurrentDate("d", UpdateDefinitionCurrentDateType.Timestamp).Render(args).Should().Be(BsonDocument.Parse("{ $currentDate : { d : { $type : 'timestamp' } } }"));
            Record.Exception(() => bsonUpdate.CurrentDate("d", (UpdateDefinitionCurrentDateType)5)).Should().BeOfType<InvalidOperationException>();
            bsonUpdate.BitwiseAnd("a", 1).Render(args).Should().Be(BsonDocument.Parse("{ $bit : { a : { and : 1 } } }"));

            // PushEach: the sort is optional (null by default, null explicitly), slice and position are optional
            update.PushEach(x => x.Values, new[] { 1, 2 }).Render(docArgs).Should().Be(BsonDocument.Parse("{ $push : { Values : { $each : [1, 2] } } }"));
            update.PushEach(x => x.Values, new[] { 1 }, sort: null).Render(docArgs).Should().Be(BsonDocument.Parse("{ $push : { Values : { $each : [1] } } }"));
            update.PushEach(x => x.Values, new[] { 1 }, slice: 3, position: 0, sort: Builders<int>.Sort.Ascending()).Render(docArgs)
                .Should().Be(BsonDocument.Parse("{ $push : { Values : { $each : [1], $slice : 3, $position : 0, $sort : 1 } } }"));

            // a field without a field serializer falls back to the registry for its items; a non-array serializer throws
            bsonUpdate.Push("a", 1).Render(args).Should().Be(BsonDocument.Parse("{ $push : { a : 1 } }"));
            var pushOnString = update.Push("Name", "x");
            Record.Exception(() => pushOnString.Render(docArgs)).Should().BeOfType<InvalidOperationException>();

            // Rename's new name reaches new BsonDocument(name, value), which rejects null at render
            var renameToNull = bsonUpdate.Rename("a", null);
            AssertThrowsArgumentNull("value", () => renameToNull.Render(args));

            // guards: fields and selectors (ExpressionFieldDefinition), values shells, filters, pipeline
            AssertThrowsArgumentNull("field", () => bsonUpdate.Set((FieldDefinition<BsonDocument, int>)null, 1));
            AssertThrowsArgumentNull("field", () => bsonUpdate.Unset((FieldDefinition<BsonDocument>)null));
            AssertThrowsArgumentNull("field", () => bsonUpdate.Push((FieldDefinition<BsonDocument>)null, 1));
            AssertThrowsArgumentNull("expression", () => update.Set((Expression<Func<Doc, string>>)null, "a"));
            AssertThrowsArgumentNull("expression", () => update.Unset((Expression<Func<Doc, object>>)null));
            AssertThrowsArgumentNull("expression", () => update.Push((Expression<Func<Doc, IEnumerable<int>>>)null, 1));
            AssertThrowsArgumentNull("values", () => bsonUpdate.PushEach("a", (IEnumerable<int>)null));
            AssertThrowsArgumentNull("values", () => bsonUpdate.AddToSetEach("a", (IEnumerable<int>)null));
            AssertThrowsArgumentNull("values", () => bsonUpdate.PullAll("a", (IEnumerable<int>)null));
            AssertThrowsArgumentNull("filter", () => bsonUpdate.PullFilter("a", (FilterDefinition<BsonDocument>)null));
            AssertThrowsArgumentNull("expression", () => update.PullFilter(x => x.Values, (Expression<Func<int, bool>>)null));
            AssertThrowsArgumentNull("pipeline", () => bsonUpdate.Pipeline(null));
        }

        [Fact]
        public void UpdateDefinitionBuilder_combine_behavior()
        {
            var args = BsonDocumentArgs();
            var update = Builders<BsonDocument>.Update;
            update.Combine().Render(args).Should().Be(new BsonDocument());
            update.Combine(Enumerable.Empty<UpdateDefinition<BsonDocument>>()).Render(args).Should().Be(new BsonDocument());
            update.Set("a", 1).Inc("b", 2).Unset("c").Render(args).Should().Be(BsonDocument.Parse("{ $set : { a : 1 }, $inc : { b : 2 }, $unset : { c : 1 } }"));
            update.Combine(update.Set("a", 1), update.Set("a", 2)).Render(args).Should().Be(BsonDocument.Parse("{ $set : { a : 2 } }"));

            // a null receiver or element is stored and dereferenced at render
            var fromNullReceiver = ((UpdateDefinition<BsonDocument>)null).Set("a", 1);
            Record.Exception(() => fromNullReceiver.Render(args)).Should().BeOfType<NullReferenceException>();
            var withNullElement = update.Combine(update.Set("a", 1), null);
            Record.Exception(() => withNullElement.Render(args)).Should().BeOfType<NullReferenceException>();

            AssertThrowsArgumentNull("updates", () => update.Combine((UpdateDefinition<BsonDocument>[])null));
            AssertThrowsArgumentNull("updates", () => update.Combine((IEnumerable<UpdateDefinition<BsonDocument>>)null));
            var pipeline = new PipelineStagePipelineDefinition<BsonDocument, BsonDocument>(new IPipelineStageDefinition[] { new BsonDocumentPipelineStageDefinition<BsonDocument, BsonDocument>(BsonDocument.Parse("{ $set : { a : 1 } }")) });
            Record.Exception(() => update.Combine(update.Pipeline(pipeline), update.Set("b", 1))).Should().BeOfType<InvalidOperationException>();
        }

        // ---- Task 6: projection definition builder ----

        private const int NestedProjectionExtensionsCount = 16; // 15 selector Funcs + the ElemMatch predicate Func
        private const int NestedProjectionBuilderCount = 19; // 16 selector Funcs (incl. 8 generic Meta*) + the ElemMatch predicate Func + the two Combine elements

        [Fact]
        public void ProjectionDefinitionBuilder_state()
        {
            var extensions = typeof(ProjectionDefinitionExtensions);
            AssertTypedSweep(extensions);
            AssertObjectSelectors(extensions).Should().Be(13);
            AssertNullableResultSelectors(extensions, IsEnumerable).Should().Be(2);
            AssertNestedTypeArguments(extensions).Should().Be(NestedProjectionExtensionsCount);

            var builder = typeof(ProjectionDefinitionBuilder<>);
            AssertTypedSweep(builder, "As(IBsonSerializer`1).projectionSerializer");
            AssertObjectSelectors(builder).Should().Be(5);
            AssertNullableResultSelectors(builder, IsEnumerable).Should().Be(2);
            AssertNestedTypeArguments(builder).Should().Be(NestedProjectionBuilderCount);
            // the Combine shells are non-null with non-null elements (each projection is rendered)
            ElementState(Param(Method(typeof(ProjectionDefinitionBuilder<BsonDocument>), "Combine", typeof(ProjectionDefinition<BsonDocument>[])), 0)).Should().Be(NullabilityState.NotNull);
            ElementState(Param(Method(typeof(ProjectionDefinitionBuilder<BsonDocument>), "Combine", typeof(IEnumerable<ProjectionDefinition<BsonDocument>>)), 0)).Should().Be(NullabilityState.NotNull);

            foreach (var name in new[] { "CombinedProjectionDefinition`1", "ElementMatchProjectionDefinition`2", "SingleFieldProjectionDefinition`1" })
            {
                AssertTypedSweep(DriverType(name));
            }
            AssertTypedSweep(DriverType("SliceProjectionDefinition`1"), ".ctor(FieldDefinition`1,BsonValue,BsonValue).skip");

            // SliceProjectionDefinition: the two-argument constructor leaves _skip null (Render tests it); ElementMatchProjectionDefinition stores the filter unguarded
            const BindingFlags fieldFlags = BindingFlags.NonPublic | BindingFlags.Instance;
            var slice = DriverType("SliceProjectionDefinition`1");
            __context.Create(slice.GetField("_skip", fieldFlags)).ReadState.Should().Be(NullabilityState.Nullable);
            __context.Create(slice.GetField("_limit", fieldFlags)).ReadState.Should().Be(NullabilityState.NotNull);
            __context.Create(slice.GetField("_field", fieldFlags)).ReadState.Should().Be(NullabilityState.NotNull);
            __context.Create(DriverType("ElementMatchProjectionDefinition`2").GetField("_filter", fieldFlags)).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void ProjectionDefinitionBuilder_fields_meta_and_slice_behavior()
        {
            var docArgs = DocArgs();
            var findArgs = docArgs with { RenderForFind = true };
            var projection = Builders<Doc>.Projection;

            // the object? selectors (U1) render member paths, including over a nullable member
            projection.Include(x => x.Name).Render(docArgs).Should().Be(BsonDocument.Parse("{ n : 1 }"));
            projection.Exclude(x => x.Name).Render(docArgs).Should().Be(BsonDocument.Parse("{ n : 0 }"));
            projection.Include(x => x.Name).Exclude("_id").Render(docArgs).Should().Be(BsonDocument.Parse("{ n : 1, _id : 0 }"));
            projection.SearchMeta(x => x.Name).Render(docArgs).Should().Be(BsonDocument.Parse("{ n : '$$SEARCH_META' }"));
            projection.Include("Values").MetaTextScore(x => x.Name).Render(docArgs).Should().Be(BsonDocument.Parse("{ Values : 1, n : { $meta : 'textScore' } }"));

            // Meta and the meta shortcuts (generic TField selectors on the builder, object? selectors on the extensions)
            projection.Meta("s", "textScore").Render(docArgs).Should().Be(BsonDocument.Parse("{ s : { $meta : 'textScore' } }"));
            projection.MetaTextScore("score").Render(docArgs).Should().Be(BsonDocument.Parse("{ score : { $meta : 'textScore' } }"));
            projection.MetaScore(x => x.Name).Render(docArgs).Should().Be(BsonDocument.Parse("{ n : { $meta : 'score' } }"));
            projection.MetaScoreDetails(x => x.Name).Render(docArgs).Should().Be(BsonDocument.Parse("{ n : { $meta : 'scoreDetails' } }"));
            projection.MetaSearchHighlights(x => x.Name).Render(docArgs).Should().Be(BsonDocument.Parse("{ n : { $meta : 'searchHighlights' } }"));
            projection.MetaSearchScore(x => x.Name).Render(docArgs).Should().Be(BsonDocument.Parse("{ n : { $meta : 'searchScore' } }"));
            projection.MetaSearchScoreDetails(x => x.Name).Render(docArgs).Should().Be(BsonDocument.Parse("{ n : { $meta : 'searchScoreDetails' } }"));
            projection.MetaSearchSequenceToken(x => x.Name).Render(docArgs).Should().Be(BsonDocument.Parse("{ n : { $meta : 'searchSequenceToken' } }"));
            projection.MetaVectorSearchScore(x => x.Name).Render(docArgs).Should().Be(BsonDocument.Parse("{ n : { $meta : 'vectorSearchScore' } }"));
            projection.Include("Values").Meta("s", "searchScore").Render(docArgs).Should().Be(BsonDocument.Parse("{ Values : 1, s : { $meta : 'searchScore' } }"));
            // a null meta field name reaches new BsonDocument("$meta", value), which rejects it immediately
            AssertThrowsArgumentNull("value", () => projection.Meta("s", null));

            // Slice: without a skip (_skip null) and with one, for find and for aggregation
            projection.Slice(x => x.Values, 5).Render(findArgs).Should().Be(BsonDocument.Parse("{ Values : { $slice : 5 } }"));
            projection.Slice(x => x.Values, 1, 5).Render(findArgs).Should().Be(BsonDocument.Parse("{ Values : { $slice : [1, 5] } }"));
            projection.Slice(x => x.Values, 5).Render(docArgs).Should().Be(BsonDocument.Parse("{ Values : { $slice : ['$Values', 5] } }"));
            projection.Slice(x => x.Values, 1, 5).Render(docArgs).Should().Be(BsonDocument.Parse("{ Values : { $slice : ['$Values', 1, 5] } }"));
            projection.Include(x => x.Name).Slice("Values", 2).Render(findArgs).Should().Be(BsonDocument.Parse("{ n : 1, Values : { $slice : 2 } }"));

            // As: always renders a null Document; the optional result serializer only affects ProjectionSerializer (null falls back to args.GetSerializer, as before); Expression guards
            projection.As<BsonDocument>().Render(docArgs).Document.Should().BeNull();
            projection.As<BsonDocument>(null).Render(docArgs).ProjectionSerializer.Should().BeOfType<BsonDocumentSerializer>(); // falls back to args.GetSerializer
            projection.As(BsonDocumentSerializer.Instance).Render(docArgs).ProjectionSerializer.Should().BeSameAs(BsonDocumentSerializer.Instance);
            projection.Expression(x => x.Name).Render(findArgs).Document.Should().Be(BsonDocument.Parse("{ n : 1, _id : 0 }"));
            AssertThrowsArgumentNull("expression", () => projection.Expression((Expression<Func<Doc, string>>)null));

            // guards: fields (SingleField/Slice/ElementMatch constructors) and selectors (ExpressionFieldDefinition)
            AssertThrowsArgumentNull("field", () => projection.Include((FieldDefinition<Doc>)null));
            AssertThrowsArgumentNull("field", () => projection.Exclude((FieldDefinition<Doc>)null));
            AssertThrowsArgumentNull("field", () => projection.Meta(null, "textScore"));
            AssertThrowsArgumentNull("field", () => projection.SearchMeta((FieldDefinition<Doc>)null));
            AssertThrowsArgumentNull("field", () => projection.Slice((FieldDefinition<Doc>)null, 1));
            AssertThrowsArgumentNull("field", () => projection.Slice((FieldDefinition<Doc>)null, 1, 2));
            AssertThrowsArgumentNull("expression", () => projection.Include((Expression<Func<Doc, object>>)null));
            AssertThrowsArgumentNull("expression", () => projection.Slice((Expression<Func<Doc, object>>)null, 1));
            AssertThrowsArgumentNull("expression", () => projection.MetaTextScore((Expression<Func<Doc, string>>)null));
        }

        [Fact]
        public void ProjectionDefinitionBuilder_elem_match_and_combine_behavior()
        {
            var args = BsonDocumentArgs();
            var projection = Builders<BsonDocument>.Projection;

            // ElemMatch: the IEnumerable<TItem>? selectors (U2) render member paths; a field without a field serializer falls back to the registry
            Builders<Doc>.Projection.ElemMatch(x => x.Values, v => v > 1).Render(DocArgs())["Values"].AsBsonDocument.Names.Should().Equal("$elemMatch");
            Builders<Doc>.Projection.ElemMatch(x => x.Values, (FilterDefinition<int>)"{ $gt : 1 }").Render(DocArgs()).Should().Be(BsonDocument.Parse("{ Values : { $elemMatch : { $gt : 1 } } }"));
            projection.ElemMatch<BsonDocument>("a", "{ b : 1 }").Render(args).Should().Be(BsonDocument.Parse("{ a : { $elemMatch : { b : 1 } } }"));
            projection.Include("x").ElemMatch<BsonDocument, BsonDocument>("a", "{ b : 1 }").Render(args).Should().Be(BsonDocument.Parse("{ x : 1, a : { $elemMatch : { b : 1 } } }"));
            // a non-array field serializer throws; a null filter is stored unguarded and fails at render
            var elemMatchOnString = Builders<Doc>.Projection.ElemMatch<BsonDocument>("Name", "{ b : 1 }");
            Record.Exception(() => elemMatchOnString.Render(DocArgs())).Should().BeOfType<InvalidOperationException>();
            var elemMatchWithNullFilter = projection.ElemMatch("a", (FilterDefinition<BsonDocument>)null);
            Record.Exception(() => elemMatchWithNullFilter.Render(args)).Should().BeOfType<NullReferenceException>();
            AssertThrowsArgumentNull("field", () => projection.ElemMatch((FieldDefinition<BsonDocument>)null, (FilterDefinition<BsonDocument>)"{ b : 1 }"));
            AssertThrowsArgumentNull("expression", () => Builders<Doc>.Projection.ElemMatch((Expression<Func<Doc, IEnumerable<int>>>)null, v => v > 1));
            AssertThrowsArgumentNull("expression", () => Builders<Doc>.Projection.ElemMatch(x => x.Values, (Expression<Func<int, bool>>)null));

            // Combine: empty renders { }, nested combinations are unwound, the last one wins
            projection.Combine().Render(args).Should().Be(new BsonDocument());
            projection.Combine(Enumerable.Empty<ProjectionDefinition<BsonDocument>>()).Render(args).Should().Be(new BsonDocument());
            projection.Combine(projection.Include("a"), projection.Combine(projection.Include("b"), projection.Exclude("a"))).Render(args)
                .Should().Be(BsonDocument.Parse("{ b : 1, a : 0 }"));
            projection.Include("a").Exclude("b").Slice("c", 1, 2).Render(args)
                .Should().Be(BsonDocument.Parse("{ a : 1, b : 0, c : { $slice : ['$c', 1, 2] } }"));

            // a null receiver or element is stored and dereferenced at render; the shells are guarded
            var fromNullReceiver = ((ProjectionDefinition<BsonDocument>)null).Include("a");
            Record.Exception(() => fromNullReceiver.Render(args)).Should().BeOfType<NullReferenceException>();
            var withNullElement = projection.Combine(projection.Include("a"), null);
            Record.Exception(() => withNullElement.Render(args)).Should().BeOfType<NullReferenceException>();
            AssertThrowsArgumentNull("projections", () => projection.Combine((ProjectionDefinition<BsonDocument>[])null));
            AssertThrowsArgumentNull("projections", () => projection.Combine((IEnumerable<ProjectionDefinition<BsonDocument>>)null));
        }

        // ---- Task 7: pipeline stage and pipeline definition builders ----

        // nested NotNull nodes: 40 selector Funcs, 2 Expression elements (Densify), 18 BsonDocument and 3 BsonValue type arguments,
        // 6 pipeline, 4 facet and 3 field elements, 4 string map keys, 6 ISetWindowFieldsPartition, 3 IGrouping and 1 AggregateBucketAutoResultId
        // nodes, 3 IEnumerable, 3 ChangeStreamDocument and 3 NoPipelineInput type arguments and 11 result types (hand-checked listing in the report)
        private const int NestedStageBuilderCount = 110;
        private const int NestedPipelineBuilderCount = 116; // the same + the ChangeStreamDocument (2) and NoPipelineInput (4) type arguments of the receivers

        // The nullable parameters of PipelineStageDefinitionBuilder (typed sweep keys): the optional options and
        // serializers, and the parameters whose body tolerates null (null-checked or defaulted). Everything else is
        // NotNull (guarded, forwarded to a guard, or dereferenced at render). PipelineDefinitionBuilder mirrors these
        // with the pipeline receiver prepended (see PipelineBuilderNullable and the parity test).
        private static readonly string[] __stageBuilderNullable =
        {
            "Bucket(AggregateExpressionDefinition`2,IEnumerable`1,AggregateBucketOptions`1).options",
            "Bucket(AggregateExpressionDefinition`2,IEnumerable`1,ProjectionDefinition`2,AggregateBucketOptions`1).options",
            "Bucket(Expression`1,IEnumerable`1,AggregateBucketOptions`1).options",
            "Bucket(Expression`1,IEnumerable`1,Expression`1,AggregateBucketOptions`1).options",
            "BucketAuto(AggregateExpressionDefinition`2,Int32,AggregateBucketAutoOptions).options",
            "BucketAuto(AggregateExpressionDefinition`2,Int32,ProjectionDefinition`2,AggregateBucketAutoOptions).options",
            "BucketAuto(Expression`1,Int32,AggregateBucketAutoOptions).options",
            "BucketAuto(Expression`1,Int32,Expression`1,AggregateBucketAutoOptions).options",
            "ChangeStream(ChangeStreamStageOptions).options",
            "Densify(FieldDefinition`1,DensifyRange,IEnumerable`1).partitionByFields",
            "Densify(FieldDefinition`1,DensifyRange,FieldDefinition`1[]).partitionByFields",
            "Densify(Expression`1,DensifyRange,IEnumerable`1).partitionByFields",
            "Densify(Expression`1,DensifyRange,Expression`1[]).partitionByFields",
            "Documents(AggregateExpressionDefinition`2,IBsonSerializer`1).documentSerializer",
            "Documents(IEnumerable`1,IBsonSerializer`1).documentSerializer",
            "Facet(IEnumerable`1,AggregateFacetOptions`1).options",
            "GeoNear(GeoJsonPoint`1,GeoNearOptions`2).options",
            "GeoNear(Double[],GeoNearOptions`2).options",
            "GraphLookup(IMongoCollection`1,FieldDefinition`2,FieldDefinition`2,AggregateExpressionDefinition`2,FieldDefinition`2,FieldDefinition`2,AggregateGraphLookupOptions`3).depthField",
            "GraphLookup(IMongoCollection`1,FieldDefinition`2,FieldDefinition`2,AggregateExpressionDefinition`2,FieldDefinition`2,FieldDefinition`2,AggregateGraphLookupOptions`3).options",
            "GraphLookup(IMongoCollection`1,FieldDefinition`2,FieldDefinition`2,AggregateExpressionDefinition`2,FieldDefinition`2,AggregateGraphLookupOptions`3).options",
            "GraphLookup(IMongoCollection`1,FieldDefinition`2,FieldDefinition`2,AggregateExpressionDefinition`2,FieldDefinition`2,FieldDefinition`2).depthField",
            "GraphLookup(IMongoCollection`1,Expression`1,Expression`1,Expression`1,Expression`1,AggregateGraphLookupOptions`3).options",
            "GraphLookup(IMongoCollection`1,Expression`1,Expression`1,Expression`1,Expression`1,Expression`1,AggregateGraphLookupOptions`3).options",
            "Lookup(IMongoCollection`1,FieldDefinition`1,FieldDefinition`1,FieldDefinition`1,AggregateLookupOptions`2).options",
            "Lookup(IMongoCollection`1,Expression`1,Expression`1,Expression`1,AggregateLookupOptions`2).options",
            "Lookup(IMongoCollection`1,BsonDocument,PipelineDefinition`2,FieldDefinition`2,AggregateLookupOptions`2).let",
            "Lookup(IMongoCollection`1,BsonDocument,PipelineDefinition`2,FieldDefinition`2,AggregateLookupOptions`2).options",
            "Lookup(IMongoCollection`1,BsonDocument,PipelineDefinition`2,Expression`1,AggregateLookupOptions`2).let",
            "Lookup(IMongoCollection`1,BsonDocument,PipelineDefinition`2,Expression`1,AggregateLookupOptions`2).options",
            "OfType(IBsonSerializer`1).outputSerializer",
            "Out(IMongoCollection`1,TimeSeriesOptions).timeSeriesOptions",
            "RankFusion(Dictionary`2,Dictionary`2,RankFusionOptions`1).weights",
            "RankFusion(Dictionary`2,Dictionary`2,RankFusionOptions`1).options",
            "RankFusion(PipelineDefinition`2[],RankFusionOptions`1).options",
            "RankFusion(ValueTuple`2[],RankFusionOptions`1).options",
            "ScoreFusion(Dictionary`2,ScoreFusionNormalization,Dictionary`2,ScoreFusionOptions`1).weights",
            "ScoreFusion(Dictionary`2,ScoreFusionNormalization,Dictionary`2,ScoreFusionOptions`1).options",
            "ScoreFusion(PipelineDefinition`2[],ScoreFusionNormalization,ScoreFusionOptions`1).options",
            "ScoreFusion(ValueTuple`2[],ScoreFusionNormalization,ScoreFusionOptions`1).options",
            "Search(SearchDefinition`1,SearchHighlightOptions`1,String,SearchCountOptions,Boolean,Boolean).highlight",
            "Search(SearchDefinition`1,SearchHighlightOptions`1,String,SearchCountOptions,Boolean,Boolean).indexName",
            "Search(SearchDefinition`1,SearchHighlightOptions`1,String,SearchCountOptions,Boolean,Boolean).count",
            "Search(SearchDefinition`1,SearchOptions`1).searchOptions",
            "Search(SearchDefinition`1,FieldDefinition`2,SearchOptions`1).returnScope",
            "Search(SearchDefinition`1,FieldDefinition`2,SearchOptions`1).searchOptions",
            "SearchMeta(SearchDefinition`1,String,SearchCountOptions).indexName",
            "SearchMeta(SearchDefinition`1,String,SearchCountOptions).count",
            "SearchMeta(SearchDefinition`1,FieldDefinition`1,String,SearchCountOptions).returnScope",
            "SearchMeta(SearchDefinition`1,FieldDefinition`1,String,SearchCountOptions).indexName",
            "SearchMeta(SearchDefinition`1,FieldDefinition`1,String,SearchCountOptions).count",
            "UnionWith(IMongoCollection`1,PipelineDefinition`2).withPipeline",
            "Unwind(FieldDefinition`1,AggregateUnwindOptions`1).options",
            "Unwind(Expression`1,AggregateUnwindOptions`1).options",
            "VectorSearch(Expression`1,QueryVector,Int32,VectorSearchOptions`1).options",
            "VectorSearch(FieldDefinition`1,QueryVector,Int32,VectorSearchOptions`1).options"
        };

        private static string[] PipelineBuilderNullable() =>
            __stageBuilderNullable
                .Select(key => key.Insert(key.IndexOf('(') + 1, "PipelineDefinition`2,"))
                .Concat(new[]
                {
                    "AppendStage(PipelineDefinition`2,PipelineStageDefinition`2,IBsonSerializer`1).outputSerializer",
                    "As(PipelineDefinition`2,IBsonSerializer`1).outputSerializer",
                    "For(IBsonSerializer`1).inputSerializer"
                })
                .ToArray();

        // The result state of the selector inside an IEnumerable<Expression<Func<T, object>>> or Expression<Func<T, object>>[] shell.
        private static NullabilityState ElementSelectorResult(ParameterInfo parameter)
        {
            var info = __context.Create(parameter);
            var element = info.ElementType ?? info.GenericTypeArguments[0];
            return element.GenericTypeArguments[0].GenericTypeArguments[1].ReadState;
        }

        private static void AssertDensifyElementSelectors(Type type)
        {
            var shells = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(m => m.Name == "Densify")
                .Select(m => m.GetParameters().Last())
                .Where(p => (p.ParameterType.IsArray ? p.ParameterType.GetElementType() : p.ParameterType.GetGenericArguments()[0]) is var element && IsObjectSelector(element))
                .ToList();
            shells.Should().HaveCount(2, $"{type.Name} has two Densify overloads with object selector elements");
            foreach (var shell in shells)
            {
                ElementSelectorResult(shell).Should().Be(NullabilityState.Nullable, $"{type.Name}.Densify {shell.ParameterType.Name} element selector result");
            }
        }

        [Fact]
        public void PipelineStageDefinitionBuilder_state()
        {
            var type = typeof(PipelineStageDefinitionBuilder);
            AssertTypedSweep(type, __stageBuilderNullable);
            AssertObjectSelectors(type).Should().Be(7); // Densify x2, Lookup x3, Unwind x2 (U1)
            AssertDensifyElementSelectors(type); // + the 2 element selectors of the Densify partitionByFields shells
            // nested type arguments and elements: the shell elements (facets, fields, pipelines, the tuple pipelines), the
            // string keys of the pipeline/weight maps, the fixed type arguments and every selector Func are NotNull
            AssertNestedTypeArguments(type).Should().Be(NestedStageBuilderCount);

            // internal and private members
            const BindingFlags privateFlags = BindingFlags.NonPublic | BindingFlags.Static;
            var internalGeoNear = type.GetMethods(privateFlags).Single(m => m.Name == "GeoNear");
            Param(internalGeoNear, 1).ReadState.Should().Be(NullabilityState.Nullable); // options defaults to null; the TPoint near (param 0) is a bare type parameter and is not asserted
            Return(internalGeoNear).ReadState.Should().Be(NullabilityState.NotNull);
            var combination = type.GetMethod("BuildScoreFusionCombination", privateFlags);
            Return(combination).ReadState.Should().Be(NullabilityState.Nullable); // no weights, method or expression
            Param(combination, 0).ReadState.Should().Be(NullabilityState.Nullable);
            Param(combination, 1).ReadState.Should().Be(NullabilityState.Nullable);
            var scoreFusionCore = type.GetMethod("ScoreFusionCore", privateFlags);
            Param(scoreFusionCore, 0).ReadState.Should().Be(NullabilityState.NotNull);
            Param(scoreFusionCore, 2).ReadState.Should().Be(NullabilityState.Nullable);
            Param(scoreFusionCore, 3).ReadState.Should().Be(NullabilityState.Nullable);
            var withWeights = type.GetMethod("BuildAutoNamedPipelineMapWithWeights", privateFlags);
            Return(withWeights).GenericTypeArguments.Select(a => a.ReadState).Should().Equal(NullabilityState.NotNull, NullabilityState.NotNull);

            AssertTypedSweep(DriverType("ExpressionProjectionDefinition`2"));
            AssertTypedSweep(DriverType("SortPipelineStageDefinition`1"));
        }

        [Fact]
        public void PipelineDefinitionBuilder_state()
        {
            var type = typeof(PipelineDefinitionBuilder);
            AssertTypedSweep(type, PipelineBuilderNullable());
            AssertObjectSelectors(type).Should().Be(7); // Densify x2, Lookup x3, Unwind x2 (U1)
            AssertDensifyElementSelectors(type); // + the 2 element selectors (9 in all, the plan's count)
            AssertNestedTypeArguments(type).Should().Be(NestedPipelineBuilderCount);

            // the public pipeline classes store an optional output (or input) serializer and return it as is (row 106)
            AssertTypedSweep(typeof(AppendedStagePipelineDefinition<,,>), ".ctor(PipelineDefinition`2,PipelineStageDefinition`2,IBsonSerializer`1).outputSerializer", "OutputSerializer");
            AssertTypedSweep(typeof(EmptyPipelineDefinition<>), ".ctor(IBsonSerializer`1).inputSerializer", "OutputSerializer");
            AssertTypedSweep(typeof(PrependedStagePipelineDefinition<,,>), ".ctor(PipelineStageDefinition`2,PipelineDefinition`2,IBsonSerializer`1).outputSerializer", "OutputSerializer");
            AssertTypedSweep(typeof(ReplaceOutputSerializerPipelineDefinition<,,>), ".ctor(PipelineDefinition`2,IBsonSerializer`1).outputSerializer", "OutputSerializer");
            const BindingFlags fieldFlags = BindingFlags.NonPublic | BindingFlags.Instance;
            foreach (var (pipelineType, field) in new[]
            {
                (typeof(AppendedStagePipelineDefinition<,,>), "_outputSerializer"), (typeof(EmptyPipelineDefinition<>), "_inputSerializer"),
                (typeof(PrependedStagePipelineDefinition<,,>), "_outputSerializer"), (typeof(ReplaceOutputSerializerPipelineDefinition<,,>), "_outputSerializer")
            })
            {
                __context.Create(pipelineType.GetField(field, fieldFlags)).ReadState.Should().Be(NullabilityState.Nullable, $"{pipelineType.Name}.{field}");
                ElementState(Property(pipelineType, "Stages")).Should().Be(NullabilityState.NotNull, $"{pipelineType.Name}.Stages elements");
            }
        }

        private static string Shape(Type type) =>
            type.IsGenericParameter ? "T" :
            type.IsArray ? Shape(type.GetElementType()) + "[]" :
            type.IsGenericType ? $"{type.GetGenericTypeDefinition().Name}<{string.Join(",", type.GetGenericArguments().Select(Shape))}>" :
            type.Name;

        // Top-level and nested read states; type parameters (Unknown, TFM-variable) are masked as T.
        private static string States(NullabilityInfo info) =>
            (info.Type.IsGenericParameter ? "T" : info.ReadState.ToString()) +
            (info.ElementType != null ? "[" + States(info.ElementType) + "]" : "") +
            (info.GenericTypeArguments.Length > 0 ? "<" + string.Join(",", info.GenericTypeArguments.Select(States)) + ">" : "");

        // Each PipelineDefinitionBuilder extension (other than AppendStage, As and For) appends the PipelineStageDefinitionBuilder
        // stage of the same name, forwarding every parameter after the receiver: matched by name and parameter shape, each
        // forwarded parameter carries the same annotations (top level and nested) as the stage parameter it feeds.
        [Fact]
        public void PipelineDefinitionBuilder_mirrors_PipelineStageDefinitionBuilder()
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var stageMethods = typeof(PipelineStageDefinitionBuilder).GetMethods(flags);
            var forwarding = typeof(PipelineDefinitionBuilder).GetMethods(flags).Where(m => m.Name is not ("AppendStage" or "As" or "For")).ToList();
            stageMethods.Should().HaveCount(82);
            forwarding.Should().HaveCount(82);

            var pairs = 0;
            var matchedStages = new HashSet<MethodInfo>();
            foreach (var method in forwarding)
            {
                var forwarded = method.GetParameters().Skip(1).ToArray();
                var shape = string.Join(",", forwarded.Select(p => Shape(p.ParameterType)));
                var twins = stageMethods.Where(s => s.Name == method.Name && string.Join(",", s.GetParameters().Select(p => Shape(p.ParameterType))) == shape).ToList();
                twins.Should().NotBeEmpty($"PipelineDefinitionBuilder.{method.Name}({shape}) should have a stage twin");
                foreach (var twin in twins)
                {
                    var twinParameters = twin.GetParameters();
                    for (var i = 0; i < forwarded.Length; i++)
                    {
                        States(__context.Create(forwarded[i])).Should().Be(States(__context.Create(twinParameters[i])), $"{method.Name}({shape}) parameter {forwarded[i].Name}");
                    }
                    matchedStages.Add(twin);
                    pairs++;
                }
            }
            matchedStages.Should().HaveCount(82, "every stage method has a pipeline twin");
            pairs.Should().Be(84); // the two params Facet overloads share a shape, so each matches both stage twins
        }

        // The nullability of a where-clause constraint type is stored as a NullableAttribute on the GenericParamConstraint
        // metadata row, which System.Reflection does not expose (NullabilityInfoContext does not cover constraints), so it
        // is read with System.Reflection.Metadata. Returns the top-level flag: 1 = not annotated, 2 = annotated (nullable).
        private static byte ConstraintNullableFlag(MethodInfo method, string typeParameterName)
        {
            using var peReader = new System.Reflection.PortableExecutable.PEReader(System.IO.File.OpenRead(method.Module.Assembly.Location));
            var reader = System.Reflection.Metadata.PEReaderExtensions.GetMetadataReader(peReader);
            var definition = reader.GetMethodDefinition(System.Reflection.Metadata.Ecma335.MetadataTokens.MethodDefinitionHandle(method.MetadataToken));
            var typeParameter = definition.GetGenericParameters().Select(reader.GetGenericParameter).Single(p => reader.GetString(p.Name) == typeParameterName);
            var constraint = reader.GetGenericParameterConstraint(typeParameter.GetConstraints().Single());
            foreach (var attribute in constraint.GetCustomAttributes().Select(reader.GetCustomAttribute))
            {
                var attributeTypeName = attribute.Constructor.Kind == System.Reflection.Metadata.HandleKind.MethodDefinition
                    ? reader.GetString(reader.GetTypeDefinition(reader.GetMethodDefinition((System.Reflection.Metadata.MethodDefinitionHandle)attribute.Constructor).GetDeclaringType()).Name)
                    : reader.GetMemberReference((System.Reflection.Metadata.MemberReferenceHandle)attribute.Constructor).Parent is var parent && parent.Kind == System.Reflection.Metadata.HandleKind.TypeReference
                        ? reader.GetString(reader.GetTypeReference((System.Reflection.Metadata.TypeReferenceHandle)parent).Name)
                        : null;
                if (attributeTypeName != "NullableAttribute")
                {
                    continue;
                }

                var blob = reader.GetBlobReader(attribute.Value);
                blob.ReadUInt16(); // prolog
                if (blob.Length == 5)
                {
                    return blob.ReadByte(); // NullableAttribute(byte)
                }

                blob.ReadInt32(); // NullableAttribute(byte[]): the length, then the top-level flag first
                return blob.ReadByte();
            }

            // no NullableAttribute on the constraint: the nearest NullableContextAttribute applies
            for (MemberInfo scope = method; scope != null; scope = scope.DeclaringType)
            {
                var context = scope.CustomAttributes.SingleOrDefault(a => a.AttributeType.Name == "NullableContextAttribute");
                if (context != null)
                {
                    return (byte)context.ConstructorArguments[0].Value;
                }
            }

            return 0;
        }

        [Fact]
        public void Lookup_and_GraphLookup_TAs_constraints_are_nullable()
        {
            // where TAs : IEnumerable<TAsElement>? (or IEnumerable<TFrom>?): a nullable as member (List<Other>? Others)
            // binds without CS8631/CS8621, as before the pass. Annotation-only: the as selector or field is only rendered
            // as a field name, so behavior is unchanged (pinned by the GraphLookup/Lookup renders in
            // PipelineStageDefinitionBuilder_optional_options_behavior).
            foreach (var type in new[] { typeof(PipelineStageDefinitionBuilder), typeof(PipelineDefinitionBuilder) })
            {
                var overloads = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                    .Where(m => (m.Name == "Lookup" || m.Name == "GraphLookup") && m.IsGenericMethodDefinition && m.GetGenericArguments().Any(a => a.Name == "TAs"))
                    .ToList();
                overloads.Should().HaveCount(6, $"{type.Name} has 4 GraphLookup and 2 Lookup overloads constraining TAs");
                foreach (var overload in overloads)
                {
                    var tAs = overload.GetGenericArguments().Single(a => a.Name == "TAs");
                    var constraint = tAs.GetGenericParameterConstraints().Single();
                    constraint.GetGenericTypeDefinition().Should().Be(typeof(IEnumerable<>));
                    ConstraintNullableFlag(overload, "TAs").Should().Be(2, $"{type.Name}.{overload} TAs constraint {constraint} is nullable");
                }
            }
        }

        private static IMongoCollection<TDocument> MockCollection<TDocument>(string name)
        {
            var collectionNamespace = new CollectionNamespace("db", name);
            var database = new Moq.Mock<IMongoDatabase>();
            database.SetupGet(d => d.DatabaseNamespace).Returns(collectionNamespace.DatabaseNamespace);
            var collection = new Moq.Mock<IMongoCollection<TDocument>>();
            collection.SetupGet(c => c.CollectionNamespace).Returns(collectionNamespace);
            collection.SetupGet(c => c.Database).Returns(database.Object);
            return collection.Object; // DocumentSerializer is null (UnionWith falls back to the registry)
        }

        private static BsonDocument RenderStage<TOutput>(PipelineStageDefinition<BsonDocument, TOutput> stage) => stage.Render(BsonDocumentArgs()).Documents.Single();

        [Fact]
        public void PipelineStageDefinitionBuilder_optional_options_behavior()
        {
            var args = BsonDocumentArgs();
            var groupBy = new BsonValueAggregateExpressionDefinition<BsonDocument, int>("$a");

            // the options default to null and are omitted; a set option renders (the BsonDocument.Add factories)
            RenderStage(PipelineStageDefinitionBuilder.Bucket(groupBy, new[] { 1, 2 }, options: null)).Should().Be(BsonDocument.Parse("{ $bucket : { groupBy : '$a', boundaries : [1, 2] } }"));
            RenderStage(PipelineStageDefinitionBuilder.Bucket(groupBy, new[] { 1, 2 }, new AggregateBucketOptions<int> { DefaultBucket = 3 })).Should().Be(BsonDocument.Parse("{ $bucket : { groupBy : '$a', boundaries : [1, 2], default : 3 } }"));
            RenderStage(PipelineStageDefinitionBuilder.BucketAuto(groupBy, 2, options: null)).Should().Be(BsonDocument.Parse("{ $bucketAuto : { groupBy : '$a', buckets : 2 } }"));
            RenderStage(PipelineStageDefinitionBuilder.BucketAuto(groupBy, 2, new AggregateBucketAutoOptions { Granularity = AggregateBucketAutoGranularity.R5 })).Should().Be(BsonDocument.Parse("{ $bucketAuto : { groupBy : '$a', buckets : 2, granularity : 'R5' } }"));
            RenderStage(PipelineStageDefinitionBuilder.GeoNear<BsonDocument, BsonDocument>(new[] { 1.0, 2.0 }, options: null)).Should().Be(BsonDocument.Parse("{ $geoNear : { near : [1.0, 2.0] } }"));
            RenderStage(PipelineStageDefinitionBuilder.OfType<BsonDocument, BsonDocument>(outputSerializer: null)).Should().Be(BsonDocument.Parse("{ $match : { } }"));
            PipelineStageDefinitionBuilder.OfType<BsonDocument, BsonDocument>().Render(args).OutputSerializer.Should().BeOfType<BsonDocumentSerializer>();

            // ChangeStream: null options are defaulted; the output serializer is the change stream document serializer
            var changeStream = PipelineStageDefinitionBuilder.ChangeStream<BsonDocument>().Render(args);
            changeStream.Documents.Single().Should().Be(BsonDocument.Parse("{ $changeStream : { } }"));
            changeStream.OutputSerializer.Should().BeOfType<ChangeStreamDocumentSerializer<BsonDocument>>();
            var token = new BsonDocument("_data", "x");
            RenderStage(PipelineStageDefinitionBuilder.ChangeStream<BsonDocument>(new ChangeStreamStageOptions { ResumeAfter = token })).Should().Be(new BsonDocument("$changeStream", new BsonDocument("resumeAfter", token)));

            // Densify: null partition fields (IEnumerable or params) are omitted; the range is guarded
            var range = DensifyRange.Numeric(0, 10, 1);
            var densified = new BsonDocument("$densify", new BsonDocument { { "field", "a" }, { "range", range.Render() } });
            RenderStage(PipelineStageDefinitionBuilder.Densify<BsonDocument>("a", range, (IEnumerable<FieldDefinition<BsonDocument>>)null)).Should().Be(densified);
            RenderStage(PipelineStageDefinitionBuilder.Densify<BsonDocument>("a", range, (FieldDefinition<BsonDocument>[])null)).Should().Be(densified);
            RenderStage(PipelineStageDefinitionBuilder.Densify<BsonDocument>("a", range, new FieldDefinition<BsonDocument>[0])).Should().Be(densified);
            RenderStage(PipelineStageDefinitionBuilder.Densify<BsonDocument>("a", range, "p")).Should().Be(new BsonDocument("$densify", new BsonDocument { { "field", "a" }, { "partitionByFields", new BsonArray { "p" } }, { "range", range.Render() } }));
            AssertThrowsArgumentNull("range", () => PipelineStageDefinitionBuilder.Densify<BsonDocument>("a", null, (IEnumerable<FieldDefinition<BsonDocument>>)null));

            // Documents: the serializer is optional; the expression overload does not guard its documents (NRE at render)
            var noInputArgs = new RenderArgs<NoPipelineInput>(NoPipelineInputSerializer.Instance, BsonSerializer.SerializerRegistry);
            var documents = PipelineStageDefinitionBuilder.Documents(new[] { new BsonDocument("x", 1) }, documentSerializer: null).Render(noInputArgs);
            documents.Documents.Single().Should().Be(BsonDocument.Parse("{ $documents : [{ x : 1 }] }"));
            documents.OutputSerializer.Should().BeOfType<BsonDocumentSerializer>();
            var nullDocuments = PipelineStageDefinitionBuilder.Documents<BsonDocument>((AggregateExpressionDefinition<NoPipelineInput, IEnumerable<BsonDocument>>)null);
            Record.Exception(() => nullDocuments.Render(noInputArgs)).Should().BeOfType<NullReferenceException>();

            // Facet: the options are optional
            var facet = AggregateFacet.Create("f", new EmptyPipelineDefinition<BsonDocument>().Limit(1));
            var facetStage = PipelineStageDefinitionBuilder.Facet<BsonDocument, BsonDocument>(new[] { facet }, options: null).Render(args);
            facetStage.Documents.Single().Should().Be(BsonDocument.Parse("{ $facet : { f : [{ $limit : 1 }] } }"));
            facetStage.OutputSerializer.Should().BeOfType<BsonDocumentSerializer>();

            // GraphLookup: the depth field and the options are optional (MaxDepth renders through a factory)
            var from = MockCollection<BsonDocument>("from");
            var startWith = new BsonValueAggregateExpressionDefinition<BsonDocument, BsonValue>("$s");
            RenderStage(PipelineStageDefinitionBuilder.GraphLookup<BsonDocument, BsonDocument>(from, "c", "t", startWith, "as"))
                .Should().Be(BsonDocument.Parse("{ $graphLookup : { from : 'from', connectFromField : 'c', connectToField : 't', startWith : '$s', as : 'as' } }"));
            RenderStage(PipelineStageDefinitionBuilder.GraphLookup<BsonDocument, BsonDocument, BsonValue, BsonValue, BsonValue, BsonDocument, IEnumerable<BsonDocument>, BsonDocument>(
                    from, "c", "t", startWith, "as", "d", new AggregateGraphLookupOptions<BsonDocument, BsonDocument, BsonDocument> { MaxDepth = 2 }))
                .Should().Be(BsonDocument.Parse("{ $graphLookup : { from : 'from', connectFromField : 'c', connectToField : 't', startWith : '$s', as : 'as', depthField : 'd', maxDepth : 2 } }"));

            // Lookup and Unwind default null options (the lambdas read the defaulted options); the lookup let is optional
            var foreign = MockCollection<BsonDocument>("foreign");
            RenderStage(PipelineStageDefinitionBuilder.Lookup<BsonDocument, BsonDocument, BsonDocument>(foreign, "l", "f", "as", options: null))
                .Should().Be(BsonDocument.Parse("{ $lookup : { from : 'foreign', localField : 'l', foreignField : 'f', as : 'as' } }"));
            RenderStage(PipelineStageDefinitionBuilder.Lookup<BsonDocument, BsonDocument, BsonDocument, IEnumerable<BsonDocument>, BsonDocument>(foreign, null, new EmptyPipelineDefinition<BsonDocument>().Limit(1), "as", options: null))
                .Should().Be(BsonDocument.Parse("{ $lookup : { from : 'foreign', pipeline : [{ $limit : 1 }], as : 'as' } }"));
            RenderStage(PipelineStageDefinitionBuilder.Unwind<BsonDocument>("a", options: null)).Should().Be(BsonDocument.Parse("{ $unwind : '$a' }"));
            RenderStage(PipelineStageDefinitionBuilder.Unwind<BsonDocument>("a", new AggregateUnwindOptions<BsonDocument> { IncludeArrayIndex = "i" }))
                .Should().Be(BsonDocument.Parse("{ $unwind : { path : '$a', includeArrayIndex : 'i' } }"));

            // Out: the time series options are optional; UnionWith: the pipeline is optional only when TWith == TInput
            RenderStage(PipelineStageDefinitionBuilder.Out(MockCollection<BsonDocument>("o"), timeSeriesOptions: null)).Should().Be(BsonDocument.Parse("{ $out : { db : 'db', coll : 'o' } }"));
            RenderStage(PipelineStageDefinitionBuilder.Out(MockCollection<BsonDocument>("o"), new TimeSeriesOptions("t"))).Should().Be(BsonDocument.Parse("{ $out : { db : 'db', coll : 'o', timeseries : { timeField : 't' } } }"));
            RenderStage(PipelineStageDefinitionBuilder.UnionWith<BsonDocument, BsonDocument>(MockCollection<BsonDocument>("w"), withPipeline: null)).Should().Be(BsonDocument.Parse("{ $unionWith : { coll : 'w' } }"));
            RenderStage(PipelineStageDefinitionBuilder.UnionWith(MockCollection<BsonDocument>("w"), new EmptyPipelineDefinition<BsonDocument>().Limit(1)))
                .Should().Be(BsonDocument.Parse("{ $unionWith : { coll : 'w', pipeline : [{ $limit : 1 }] } }"));
            Record.Exception(() => PipelineStageDefinitionBuilder.UnionWith<BsonDocument, object>(MockCollection<object>("w"))).Should().BeOfType<ArgumentException>().Which.ParamName.Should().Be("withPipeline");
        }

        [Fact]
        public void PipelineStageDefinitionBuilder_search_and_fusion_behavior()
        {
            var args = BsonDocumentArgs();
            var search = Builders<BsonDocument>.Search.Exists("a");

            // Search: the options, highlight, index name, count and return scope are optional
            RenderStage(PipelineStageDefinitionBuilder.Search(search, (SearchOptions<BsonDocument>)null))["$search"].AsBsonDocument.Names.Should().Equal("exists");
            RenderStage(PipelineStageDefinitionBuilder.Search(search, highlight: null, indexName: "i", count: null))["$search"].AsBsonDocument.Names.Should().Equal("exists", "index");
            var wrongOutput = PipelineStageDefinitionBuilder.Search<BsonDocument, Doc>(search, returnScope: null, searchOptions: null);
            Record.Exception(() => wrongOutput.Render(args)).Should().BeOfType<InvalidOperationException>();
            // SearchMeta: the count and return scope render through factories only when set
            RenderStage(PipelineStageDefinitionBuilder.SearchMeta(search))["$searchMeta"].AsBsonDocument.Names.Should().Equal("exists");
            RenderStage(PipelineStageDefinitionBuilder.SearchMeta(search, "r", "i", new SearchCountOptions { Type = SearchCountType.Total }))
                ["$searchMeta"].AsBsonDocument.Names.Should().Equal("exists", "count", "index", "returnScope");
            AssertThrowsArgumentNull("searchDefinition", () => PipelineStageDefinitionBuilder.SearchMeta<BsonDocument>(null));

            // RankFusion and ScoreFusion: the weights and options are optional; null pipelines are rejected
            var pipeline = new EmptyPipelineDefinition<BsonDocument>().Limit(1);
            var pipelines = new Dictionary<string, PipelineDefinition<BsonDocument, BsonDocument>> { ["p"] = pipeline };
            RenderStage(PipelineStageDefinitionBuilder.RankFusion(pipelines)).Should().Be(BsonDocument.Parse("{ $rankFusion : { input : { pipelines : { p : [{ $limit : 1 }] } } } }"));
            RenderStage(PipelineStageDefinitionBuilder.RankFusion(pipelines, new Dictionary<string, double> { ["p"] = 2 }))
                .Should().Be(BsonDocument.Parse("{ $rankFusion : { input : { pipelines : { p : [{ $limit : 1 }] } }, combination : { weights : { p : 2.0 } } } }"));
            RenderStage(PipelineStageDefinitionBuilder.RankFusion(new (PipelineDefinition<BsonDocument, BsonDocument>, double?)[] { (pipeline, 2.0), (pipeline, null) }))
                .Should().Be(BsonDocument.Parse("{ $rankFusion : { input : { pipelines : { pipeline1 : [{ $limit : 1 }], pipeline2 : [{ $limit : 1 }] } }, combination : { weights : { pipeline1 : 2.0 } } } }"));
            RenderStage(PipelineStageDefinitionBuilder.ScoreFusion(pipelines, ScoreFusionNormalization.None))
                .Should().Be(BsonDocument.Parse("{ $scoreFusion : { input : { pipelines : { p : [{ $limit : 1 }] }, normalization : 'none' } } }"));
            RenderStage(PipelineStageDefinitionBuilder.ScoreFusion(pipelines, ScoreFusionNormalization.None, new Dictionary<string, double> { ["p"] = 2 }))
                .Should().Be(BsonDocument.Parse("{ $scoreFusion : { input : { pipelines : { p : [{ $limit : 1 }] }, normalization : 'none' }, combination : { weights : { p : 2.0 } } } }"));
            AssertThrowsArgumentNull("pipelines", () => PipelineStageDefinitionBuilder.RankFusion(new Dictionary<string, PipelineDefinition<BsonDocument, BsonDocument>> { ["p"] = null }));
            AssertThrowsArgumentNull("pipelines", () => PipelineStageDefinitionBuilder.RankFusion(new PipelineDefinition<BsonDocument, BsonDocument>[] { null }));
            AssertThrowsArgumentNull("pipelinesWithWeights", () => PipelineStageDefinitionBuilder.RankFusion(new (PipelineDefinition<BsonDocument, BsonDocument>, double?)[] { (null, 1.0) }));

            // VectorSearch: the options are optional; a filter renders through a factory, a nested filter needs a nested path
            QueryVector vector = new[] { 1.0f, 2.0f };
            RenderStage(PipelineStageDefinitionBuilder.VectorSearch<BsonDocument>("v", vector, 10))["$vectorSearch"].AsBsonDocument.Names
                .Should().Equal("path", "limit", "numCandidates", "index", "queryVector");
            var filter = Builders<BsonDocument>.Filter.Eq("a", 1);
            var withFilter = RenderStage(PipelineStageDefinitionBuilder.VectorSearch<BsonDocument>("v", vector, 10, new VectorSearchOptions<BsonDocument> { Filter = filter }))["$vectorSearch"];
            withFilter.AsBsonDocument.Names.Should().Equal("path", "limit", "numCandidates", "index", "filter", "queryVector");
            withFilter["filter"].Should().Be(filter.Render(args with { RenderDollarForm = true }));
            var notNested = PipelineStageDefinitionBuilder.VectorSearch<BsonDocument>("v", vector, 10, new VectorSearchOptions<BsonDocument> { NestedFilter = filter });
            Record.Exception(() => notNested.Render(args)).Should().BeOfType<InvalidOperationException>();
            Record.Exception(() => PipelineStageDefinitionBuilder.VectorSearch<BsonDocument>("v", vector, 10, new VectorSearchOptions<BsonDocument> { Exact = true, NumberOfCandidates = 5 }))
                .Should().BeOfType<ArgumentException>();
        }

        [Fact]
        public void PipelineStageDefinitionBuilder_merge_and_projection_document_behavior()
        {
            var args = BsonDocumentArgs();
            var output = MockCollection<BsonDocument>("out");
            var whenMatchedPipeline = new EmptyPipelineDefinition<BsonDocument>().Limit(1);

            // Merge validates WhenMatched against WhenMatchedPipeline when the stage is created
            Record.Exception(() => PipelineStageDefinitionBuilder.Merge<BsonDocument, BsonDocument>(output, new MergeStageOptions<BsonDocument> { WhenMatched = MergeStageWhenMatched.Pipeline }))
                .Should().BeOfType<ArgumentException>().Which.Message.Should().Be("WhenMatchedPipeline is required when WhenMatched == Pipeline.");
            Record.Exception(() => PipelineStageDefinitionBuilder.Merge<BsonDocument, BsonDocument>(output, new MergeStageOptions<BsonDocument> { WhenMatchedPipeline = whenMatchedPipeline }))
                .Should().BeOfType<ArgumentException>();
            AssertThrowsArgumentNull("mergeOptions", () => PipelineStageDefinitionBuilder.Merge<BsonDocument, BsonDocument>(output, null));
            RenderStage(PipelineStageDefinitionBuilder.Merge<BsonDocument, BsonDocument>(output, new MergeStageOptions<BsonDocument>()))
                .Should().Be(BsonDocument.Parse("{ $merge : { into : { db : 'db', coll : 'out' } } }"));
            var options = new MergeStageOptions<BsonDocument>
            {
                OnFieldNames = new[] { "a" },
                WhenMatched = MergeStageWhenMatched.Pipeline,
                WhenMatchedPipeline = whenMatchedPipeline,
                WhenNotMatched = MergeStageWhenNotMatched.Insert
            };
            var merge = PipelineStageDefinitionBuilder.Merge<BsonDocument, BsonDocument>(output, options);
            RenderStage(merge).Should().Be(BsonDocument.Parse("{ $merge : { into : { db : 'db', coll : 'out' }, on : 'a', whenMatched : [{ $limit : 1 }], whenNotMatched : 'insert' } }"));
            RenderStage(PipelineStageDefinitionBuilder.Merge<BsonDocument, BsonDocument>(output, new MergeStageOptions<BsonDocument> { OnFieldNames = new[] { "a", "b" }, WhenMatched = MergeStageWhenMatched.Replace }))
                .Should().Be(BsonDocument.Parse("{ $merge : { into : { db : 'db', coll : 'out' }, on : ['a', 'b'], whenMatched : 'replace' } }"));
            // the stage reads the (mutable) options at render: clearing the pipeline afterwards fails with NullReferenceException, as before
            options.WhenMatchedPipeline = null;
            Record.Exception(() => merge.Render(args)).Should().BeOfType<NullReferenceException>();

            // a projection that renders a null document (client-side): $project renders no stage; $group, $bucket and $bucketAuto
            // pass the null document on, and new BsonDocument(name, value) / Add(name, value) throw (unchanged)
            var clientSide = new ClientSideDeserializationProjectionDefinition<BsonDocument, BsonDocument>();
            PipelineStageDefinitionBuilder.Project(clientSide).Render(args).Documents.Should().BeEmpty();
            AssertThrowsArgumentNull("value", () => PipelineStageDefinitionBuilder.Group(clientSide).Render(args));
            var groupBy = new BsonValueAggregateExpressionDefinition<BsonDocument, int>("$a");
            AssertThrowsArgumentNull("value", () => PipelineStageDefinitionBuilder.Bucket(groupBy, new[] { 1 }, clientSide).Render(args));
            AssertThrowsArgumentNull("value", () => PipelineStageDefinitionBuilder.BucketAuto(groupBy, 1, clientSide).Render(args));
            PipelineStageDefinitionBuilder.Project<BsonDocument, BsonDocument>(x => x).Render(args).Documents.Should().BeEmpty(); // x => x renders a null document

            // guards
            AssertThrowsArgumentNull("near", () => PipelineStageDefinitionBuilder.GeoNear<BsonDocument, BsonDocument>((double[])null));
            AssertThrowsArgumentNull("near", () => PipelineStageDefinitionBuilder.GeoNear<BsonDocument, GeoJson2DCoordinates, BsonDocument>((GeoJsonPoint<GeoJson2DCoordinates>)null));
            AssertThrowsArgumentNull("filter", () => PipelineStageDefinitionBuilder.Match((FilterDefinition<BsonDocument>)null));
            AssertThrowsArgumentNull("sort", () => PipelineStageDefinitionBuilder.Sort((SortDefinition<BsonDocument>)null));
            AssertThrowsArgumentNull("fields", () => PipelineStageDefinitionBuilder.Set((SetFieldDefinitions<BsonDocument>)null));
            AssertThrowsArgumentNull("expression", () => PipelineStageDefinitionBuilder.Set<BsonDocument, BsonDocument>((Expression<Func<BsonDocument, BsonDocument>>)null));
            AssertThrowsArgumentNull("facets", () => PipelineStageDefinitionBuilder.Facet((AggregateFacet<BsonDocument>[])null));
            AssertThrowsArgumentNull("query", () => PipelineStageDefinitionBuilder.Rerank<BsonDocument>(null, "p", 1, "m"));
            AssertThrowsArgumentNull("model", () => PipelineStageDefinitionBuilder.Rerank<BsonDocument>(RerankQuery.Text("q"), "p", 1, null));
            AssertThrowsArgumentNull("field", () => PipelineStageDefinitionBuilder.Unwind<BsonDocument>((Expression<Func<BsonDocument, object>>)null));
            AssertThrowsArgumentNull("expression", () => PipelineStageDefinitionBuilder.VectorSearch<BsonDocument, BsonValue>(null, new[] { 1.0f }, 1, null));
        }

        [Fact]
        public void PipelineDefinitionBuilder_behavior()
        {
            var args = BsonDocumentArgs();
            var empty = new EmptyPipelineDefinition<BsonDocument>();

            // the pipeline classes return their optional serializer as is; render falls back
            empty.OutputSerializer.Should().BeNull();
            empty.Render(args).OutputSerializer.Should().BeSameAs(BsonDocumentSerializer.Instance);
            new EmptyPipelineDefinition<BsonDocument>(BsonDocumentSerializer.Instance).OutputSerializer.Should().BeSameAs(BsonDocumentSerializer.Instance);
            PipelineDefinitionBuilder.For<BsonDocument>().OutputSerializer.Should().BeNull();
            var appended = empty.AppendStage(PipelineStageDefinitionBuilder.Limit<BsonDocument>(1));
            appended.Should().BeOfType<AppendedStagePipelineDefinition<BsonDocument, BsonDocument, BsonDocument>>().Which.OutputSerializer.Should().BeNull();
            appended.Render(args).OutputSerializer.Should().NotBeNull();
            var replaced = empty.As<BsonDocument, BsonDocument, BsonDocument>();
            replaced.Should().BeOfType<ReplaceOutputSerializerPipelineDefinition<BsonDocument, BsonDocument, BsonDocument>>().Which.OutputSerializer.Should().BeNull();
            replaced.Render(args).OutputSerializer.Should().BeOfType<BsonDocumentSerializer>();
            var prepended = new PrependedStagePipelineDefinition<BsonDocument, BsonDocument, BsonDocument>(PipelineStageDefinitionBuilder.Limit<BsonDocument>(1), empty);
            prepended.OutputSerializer.Should().BeNull();
            prepended.Render(args).Documents.Should().Equal(BsonDocument.Parse("{ $limit : 1 }"));
            prepended.Stages.Should().HaveCount(1);

            // Rerank, UnionWith and VectorSearch forward the receiver's (nullable) OutputSerializer to AppendStage
            QueryVector vector = new[] { 1.0f };
            empty.VectorSearch("v", vector, 10).OutputSerializer.Should().BeNull();
            new EmptyPipelineDefinition<BsonDocument>(BsonDocumentSerializer.Instance).VectorSearch("v", vector, 10).OutputSerializer.Should().BeSameAs(BsonDocumentSerializer.Instance);
            empty.UnionWith(MockCollection<BsonDocument>("w")).OutputSerializer.Should().BeNull();
            empty.Rerank(RerankQuery.Text("q"), "p", 1, "m").OutputSerializer.Should().BeNull();

            // a chained pipeline
            empty.Match("{ a : 1 }").Sort("{ a : 1 }").Project("{ a : 1 }").Limit(1).Skip(1).Count().Render(args).Documents
                .Should().Equal(BsonDocument.Parse("{ $match : { a : 1 } }"), BsonDocument.Parse("{ $sort : { a : 1 } }"), BsonDocument.Parse("{ $project : { a : 1 } }"),
                    BsonDocument.Parse("{ $limit : 1 }"), BsonDocument.Parse("{ $skip : 1 }"), BsonDocument.Parse("{ $count : 'count' }"));

            // the receivers are guarded directly or by AppendStage
            AssertThrowsArgumentNull("pipeline", () => ((PipelineDefinition<BsonDocument, BsonDocument>)null).Limit(1));
            AssertThrowsArgumentNull("pipeline", () => ((PipelineDefinition<ChangeStreamDocument<BsonDocument>, ChangeStreamDocument<BsonDocument>>)null).ChangeStreamSplitLargeEvent());
            AssertThrowsArgumentNull("pipeline", () => ((PipelineDefinition<BsonDocument, BsonDocument>)null).Set(Builders<BsonDocument>.SetFields.Set("a", 1)));
            AssertThrowsArgumentNull("pipeline", () => ((PipelineDefinition<BsonDocument, BsonDocument>)null).SetWindowFields(new BsonValueAggregateExpressionDefinition<ISetWindowFieldsPartition<BsonDocument>, BsonDocument>("{ }")));
            AssertThrowsArgumentNull("stage", () => empty.AppendStage<BsonDocument, BsonDocument, BsonDocument>(null));
            AssertThrowsArgumentNull("pipeline", () => new AppendedStagePipelineDefinition<BsonDocument, BsonDocument, BsonDocument>(null, PipelineStageDefinitionBuilder.Limit<BsonDocument>(1)));
            AssertThrowsArgumentNull("stage", () => new PrependedStagePipelineDefinition<BsonDocument, BsonDocument, BsonDocument>(null, empty));
            AssertThrowsArgumentNull("pipeline", () => new ReplaceOutputSerializerPipelineDefinition<BsonDocument, BsonDocument, BsonDocument>(null));
        }
    }
}
#endif
