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
    }
}
#endif
