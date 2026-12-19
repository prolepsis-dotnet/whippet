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
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Linq.Expressions;
using System.Net;
using System.Reflection;
using FluentAssertions;
using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Operations;
using MongoDB.Driver.Core.Servers;
using MongoDB.Driver.Linq;
using Xunit;

namespace MongoDB.Driver.Tests
{
    // Contract tests for the nullable rollout of the MongoDB.Driver root options, write models, results, errors and
    // exceptions (Pass 1j): annotations that encode a deliberate decision must be visible to consumers through
    // reflection. These tests never connect to a server; the only global side effect is that
    // BsonClassMap.Freeze may register the object class map in the default registry, which is harmless and repeatable.
    public class NullableRootOptionsContractTests
    {
        private static readonly NullabilityInfoContext __context = new NullabilityInfoContext();
        private static readonly ConnectionId __connectionId = new ConnectionId(new ServerId(new ClusterId(1), new DnsEndPoint("localhost", 27017)), 2);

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

        private static BsonDocumentFilterDefinition<BsonDocument> Filter() => new BsonDocumentFilterDefinition<BsonDocument>(new BsonDocument("x", 1));

        private static BsonDocumentUpdateDefinition<BsonDocument> Update() => new BsonDocumentUpdateDefinition<BsonDocument>(new BsonDocument("$set", new BsonDocument("x", 2)));

        private static PipelineUpdateDefinition<BsonDocument> PipelineUpdate() =>
            new PipelineUpdateDefinition<BsonDocument>(new BsonDocumentStagePipelineDefinition<BsonDocument, BsonDocument>(new[] { new BsonDocument("$set", new BsonDocument("x", 2)) }));

        private static MongoBulkWriteException<BsonDocument> CreateBulkWriteException(IEnumerable<BulkWriteError> writeErrors, WriteConcernError writeConcernError)
        {
            var processedRequests = new[] { new InsertOneModel<BsonDocument>(new BsonDocument("_id", 1)) };
            var result = new BulkWriteResult<BsonDocument>.Acknowledged(1, 0, 0, 1, 0, processedRequests, new List<BulkWriteUpsert>());
            return new MongoBulkWriteException<BsonDocument>(__connectionId, result, writeErrors, writeConcernError, new List<WriteModel<BsonDocument>>());
        }

        // ---- WriteModelType and the WriteModel<TDocument> base ----

        [Fact]
        public void WriteModel_FromCore_should_be_non_null_in_and_out()
        {
            var fromCore = Method(typeof(WriteModel<BsonDocument>), "FromCore", typeof(WriteRequest));
            Param(fromCore, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Return(fromCore).ReadState.Should().Be(NullabilityState.NotNull);
            typeof(WriteModelType).IsEnum.Should().BeTrue();

            // unset optionals of the converted models read null
            var deleteOne = (DeleteOneModel<BsonDocument>)WriteModel<BsonDocument>.FromCore(new DeleteRequest(new BsonDocument("x", 1)) { Limit = 1 });
            deleteOne.Collation.Should().BeNull();
            deleteOne.Hint.Should().BeNull();
            deleteOne.ModelType.Should().Be(WriteModelType.DeleteOne);

            var deleteMany = (DeleteManyModel<BsonDocument>)WriteModel<BsonDocument>.FromCore(new DeleteRequest(new BsonDocument("x", 1)) { Limit = 0 });
            deleteMany.Collation.Should().BeNull();
            deleteMany.ModelType.Should().Be(WriteModelType.DeleteMany);

            var updateOne = (UpdateOneModel<BsonDocument>)WriteModel<BsonDocument>.FromCore(new UpdateRequest(UpdateType.Update, new BsonDocument("x", 1), new BsonDocument("$set", new BsonDocument("x", 2))));
            updateOne.ArrayFilters.Should().BeNull();
            updateOne.Sort.Should().BeNull();

            // a wrapped document is unwrapped; a wrapped null stays null (Document is a bare TDocument)
            var document = new BsonDocument("_id", 1);
            ((InsertOneModel<BsonDocument>)WriteModel<BsonDocument>.FromCore(new InsertRequest(new BsonDocumentWrapper(document)))).Document.Should().BeSameAs(document);
            ((InsertOneModel<BsonDocument>)WriteModel<BsonDocument>.FromCore(new InsertRequest(new BsonDocumentWrapper(null)))).Document.Should().BeNull();
        }

        // ---- InsertOneModel ----

        [Fact]
        public void InsertOneModel_should_accept_and_return_any_document_because_the_constructor_is_unguarded()
        {
            // Document is a bare TDocument (reflection reports a bare type parameter as Unknown on some TFMs, so only behavior is pinned)
            var model = new InsertOneModel<BsonDocument>(null);
            model.Document.Should().BeNull();
            model.ModelType.Should().Be(WriteModelType.InsertOne);
            model.ThrowIfNotValid();
        }

        // ---- DeleteOneModel / DeleteManyModel ----

        [Theory]
        [InlineData(typeof(DeleteOneModel<BsonDocument>))]
        [InlineData(typeof(DeleteManyModel<BsonDocument>))]
        public void Delete_models_should_have_a_guarded_filter_and_nullable_options(Type type)
        {
            Param(Constructor(type, typeof(FilterDefinition<BsonDocument>)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Property(type, "Filter").ReadState.Should().Be(NullabilityState.NotNull);
            AssertReadWrite(type, "Collation", NullabilityState.Nullable);
            AssertReadWrite(type, "Hint", NullabilityState.Nullable);
        }

        [Fact]
        public void Delete_models_behavior_should_be_unchanged()
        {
            AssertThrowsArgumentNull("filter", () => new DeleteOneModel<BsonDocument>(null));
            AssertThrowsArgumentNull("filter", () => new DeleteManyModel<BsonDocument>(null));

            var deleteOne = new DeleteOneModel<BsonDocument>(Filter());
            deleteOne.Collation.Should().BeNull();
            deleteOne.Hint.Should().BeNull();
            deleteOne.ModelType.Should().Be(WriteModelType.DeleteOne);
            deleteOne.Hint = "x_1";
            deleteOne.Hint = null;
            deleteOne.Hint.Should().BeNull();

            var deleteMany = new DeleteManyModel<BsonDocument>(Filter());
            deleteMany.Collation.Should().BeNull();
            deleteMany.Hint.Should().BeNull();
            deleteMany.ModelType.Should().Be(WriteModelType.DeleteMany);
        }

        // ---- UpdateOneModel / UpdateManyModel ----

        [Theory]
        [InlineData(typeof(UpdateOneModel<BsonDocument>))]
        [InlineData(typeof(UpdateManyModel<BsonDocument>))]
        public void Update_models_should_have_a_guarded_filter_and_update_and_nullable_options(Type type)
        {
            var ctor = Constructor(type, typeof(FilterDefinition<BsonDocument>), typeof(UpdateDefinition<BsonDocument>));
            Param(ctor, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Property(type, "Filter").ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, "Update").ReadState.Should().Be(NullabilityState.NotNull);
            AssertReadWrite(type, "ArrayFilters", NullabilityState.Nullable);
            Property(type, "ArrayFilters").GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull);
            AssertReadWrite(type, "Collation", NullabilityState.Nullable);
            AssertReadWrite(type, "Hint", NullabilityState.Nullable);
            if (type == typeof(UpdateOneModel<BsonDocument>))
            {
                AssertReadWrite(type, "Sort", NullabilityState.Nullable);
            }
        }

        [Fact]
        public void UpdateOneModel_behavior_should_be_unchanged()
        {
            AssertThrowsArgumentNull("filter", () => new UpdateOneModel<BsonDocument>(null, Update()));
            AssertThrowsArgumentNull("update", () => new UpdateOneModel<BsonDocument>(Filter(), null));

            var model = new UpdateOneModel<BsonDocument>(Filter(), PipelineUpdate());
            model.ArrayFilters.Should().BeNull();
            model.Collation.Should().BeNull();
            model.Hint.Should().BeNull();
            model.Sort.Should().BeNull();
            model.IsUpsert.Should().BeFalse();
            model.ModelType.Should().Be(WriteModelType.UpdateOne);
            model.ThrowIfNotValid(); // null array filters with a pipeline update are valid

            model.ArrayFilters = new List<ArrayFilterDefinition>();
            model.ThrowIfNotValid(); // empty array filters too
            model.ArrayFilters = new[] { new BsonDocumentArrayFilterDefinition<BsonDocument>(new BsonDocument("e.x", 1)) };
            Record.Exception(() => model.ThrowIfNotValid()).Should().BeOfType<NotSupportedException>();
        }

        [Fact]
        public void UpdateManyModel_behavior_should_be_unchanged()
        {
            AssertThrowsArgumentNull("filter", () => new UpdateManyModel<BsonDocument>(null, Update()));
            AssertThrowsArgumentNull("update", () => new UpdateManyModel<BsonDocument>(Filter(), null));

            var model = new UpdateManyModel<BsonDocument>(Filter(), PipelineUpdate());
            model.ArrayFilters.Should().BeNull();
            model.Collation.Should().BeNull();
            model.Hint.Should().BeNull();
            model.ModelType.Should().Be(WriteModelType.UpdateMany);
            model.ThrowIfNotValid();

            model.ArrayFilters = new[] { new BsonDocumentArrayFilterDefinition<BsonDocument>(new BsonDocument("e.x", 1)) };
            Record.Exception(() => model.ThrowIfNotValid()).Should().BeOfType<NotSupportedException>();
        }

        // ---- ReplaceOneModel ----

        [Fact]
        public void ReplaceOneModel_should_have_a_guarded_filter_an_unguarded_replacement_and_nullable_options()
        {
            var type = typeof(ReplaceOneModel<BsonDocument>);
            Param(Constructor(type, typeof(FilterDefinition<BsonDocument>), typeof(BsonDocument)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Property(type, "Filter").ReadState.Should().Be(NullabilityState.NotNull);
            AssertReadWrite(type, "Collation", NullabilityState.Nullable);
            AssertReadWrite(type, "Hint", NullabilityState.Nullable);
            AssertReadWrite(type, "Sort", NullabilityState.Nullable);

            AssertThrowsArgumentNull("filter", () => new ReplaceOneModel<BsonDocument>(null, new BsonDocument()));
            // the replacement is a bare TDocument and is not guarded against null
            var model = new ReplaceOneModel<BsonDocument>(Filter(), null);
            model.Replacement.Should().BeNull();
            model.Collation.Should().BeNull();
            model.Hint.Should().BeNull();
            model.Sort.Should().BeNull();
            model.ModelType.Should().Be(WriteModelType.ReplaceOne);
        }

        // ---- WriteError / BulkWriteError ----

        [Fact]
        public void WriteError_should_have_a_non_null_message_and_nullable_details()
        {
            var type = typeof(WriteError);
            Property(type, nameof(WriteError.Message)).ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, nameof(WriteError.Details)).ReadState.Should().Be(NullabilityState.Nullable);
            Return(Method(type, nameof(ToString))).ReadState.Should().Be(NullabilityState.NotNull);
            var ctor = Constructor(type, typeof(ServerErrorCategory), typeof(int), typeof(string), typeof(BsonDocument));
            Param(ctor, 2).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 3).WriteState.Should().Be(NullabilityState.Nullable);

            // the creators read errInfo with GetValue("errInfo", null): no errInfo gives null Details
            var error = new WriteError(ServerErrorCategory.DuplicateKey, 11000, "dup", null);
            error.Details.Should().BeNull();
            error.ToString().Should().Be("{ Category : \"DuplicateKey\", Code : 11000, Message : \"dup\" }");
            // ToString still tolerates a null message (unreachable from product creators)
            new WriteError(ServerErrorCategory.Uncategorized, 1, null, null).ToString().Should().Be("{ Category : \"Uncategorized\", Code : 1 }");
        }

        [Fact]
        public void BulkWriteError_should_be_annotated_like_WriteError()
        {
            var type = typeof(BulkWriteError);
            var ctor = Constructor(type, typeof(int), typeof(ServerErrorCategory), typeof(int), typeof(string), typeof(BsonDocument));
            Param(ctor, 3).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 4).WriteState.Should().Be(NullabilityState.Nullable);
            var fromCore = Method(type, "FromCore", typeof(BulkWriteOperationError));
            Param(fromCore, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Return(fromCore).ReadState.Should().Be(NullabilityState.NotNull);

            var error = BulkWriteError.FromCore(new BulkWriteOperationError(3, 11000, "dup", null));
            error.Index.Should().Be(3);
            error.Category.Should().Be(ServerErrorCategory.DuplicateKey);
            error.Message.Should().Be("dup");
            error.Details.Should().BeNull();
        }

        // ---- WriteConcernError ----

        [Fact]
        public void WriteConcernError_should_have_nullable_code_name_and_details_and_non_null_message_and_labels()
        {
            var type = typeof(WriteConcernError);
            Property(type, nameof(WriteConcernError.CodeName)).ReadState.Should().Be(NullabilityState.Nullable);
            Property(type, nameof(WriteConcernError.Details)).ReadState.Should().Be(NullabilityState.Nullable);
            Property(type, nameof(WriteConcernError.Message)).ReadState.Should().Be(NullabilityState.NotNull);
            var errorLabels = Property(type, nameof(WriteConcernError.ErrorLabels));
            errorLabels.ReadState.Should().Be(NullabilityState.NotNull);
            errorLabels.GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(type, nameof(ToString))).ReadState.Should().Be(NullabilityState.NotNull);
            var ctor = Constructor(type, typeof(int), typeof(string), typeof(string), typeof(BsonDocument), typeof(IEnumerable<string>));
            Param(ctor, 1).WriteState.Should().Be(NullabilityState.Nullable);
            Param(ctor, 2).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 3).WriteState.Should().Be(NullabilityState.Nullable);
            Param(ctor, 4).WriteState.Should().Be(NullabilityState.NotNull);

            var error = new WriteConcernError(64, null, "waiting for replication timed out", null, Array.Empty<string>());
            error.CodeName.Should().BeNull();
            error.Details.Should().BeNull();
            error.ToString().Should().Be("{ Code : \"64\", Message : \"waiting for replication timed out\" }");
            // ToString still tolerates null labels and a null message (unreachable from product creators)
            new WriteConcernError(1, null, null, null, null).ToString().Should().Be("{ Code : \"1\" }");
        }

        [Fact]
        public void WriteConcernError_FromCore_should_return_null_for_null()
        {
            var fromCore = Method(typeof(WriteConcernError), "FromCore", typeof(BulkWriteConcernError));
            Param(fromCore, 0).WriteState.Should().Be(NullabilityState.Nullable);
            Return(fromCore).ReadState.Should().Be(NullabilityState.Nullable);
            fromCore.ReturnParameter.GetCustomAttribute<NotNullIfNotNullAttribute>().Should().NotBeNull()
                .And.Subject.As<NotNullIfNotNullAttribute>().ParameterName.Should().Be("error");

            WriteConcernError.FromCore(null).Should().BeNull();
            var error = WriteConcernError.FromCore(new BulkWriteConcernError(64, "WriteConcernFailed", "timeout", null, new[] { "RetryableWriteError" }));
            error.Code.Should().Be(64);
            error.CodeName.Should().Be("WriteConcernFailed");
            error.Message.Should().Be("timeout");
            error.Details.Should().BeNull();
            error.ErrorLabels.Should().Equal("RetryableWriteError");
        }

        // ---- BulkWriteUpsert ----

        [Fact]
        public void BulkWriteUpsert_should_have_a_non_null_id_and_accept_null_in_Equals()
        {
            var type = typeof(BulkWriteUpsert);
            Property(type, nameof(BulkWriteUpsert.Id)).ReadState.Should().Be(NullabilityState.NotNull);
            Param(Constructor(type, typeof(int), typeof(BsonValue)), 1).WriteState.Should().Be(NullabilityState.NotNull);
            Param(Method(type, nameof(Equals), typeof(object)), 0).WriteState.Should().Be(NullabilityState.Nullable);
            var fromCore = Method(type, "FromCore", typeof(BulkWriteOperationUpsert));
            Param(fromCore, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Return(fromCore).ReadState.Should().Be(NullabilityState.NotNull);

            var upsert = new BulkWriteUpsert(1, 10);
            upsert.Equals(null).Should().BeFalse();
            upsert.Equals(new BulkWriteUpsert(1, 10)).Should().BeTrue();
            upsert.Equals(new BulkWriteUpsert(1, 11)).Should().BeFalse();
        }

        // ---- BulkWriteResult / BulkWriteResult<TDocument> ----

        [Fact]
        public void BulkWriteResult_lists_should_be_non_null()
        {
            var baseType = typeof(BulkWriteResult);
            var upserts = Property(baseType, nameof(BulkWriteResult.Upserts));
            upserts.ReadState.Should().Be(NullabilityState.NotNull);
            upserts.GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull);

            var type = typeof(BulkWriteResult<BsonDocument>);
            var processedRequests = Property(type, nameof(BulkWriteResult<BsonDocument>.ProcessedRequests));
            processedRequests.ReadState.Should().Be(NullabilityState.NotNull);
            processedRequests.GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull);
            var fromCore = Method(type, "FromCore", typeof(BulkWriteOperationResult));
            Param(fromCore, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Return(fromCore).ReadState.Should().Be(NullabilityState.NotNull);
            var fromCoreWithRequests = Method(type, "FromCore", typeof(BulkWriteOperationResult), typeof(IReadOnlyList<WriteModel<BsonDocument>>));
            Param(fromCoreWithRequests, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Return(fromCoreWithRequests).ReadState.Should().Be(NullabilityState.NotNull);

            var acknowledged = typeof(BulkWriteResult<BsonDocument>.Acknowledged);
            var acknowledgedCtor = Constructor(acknowledged, typeof(int), typeof(long), typeof(long), typeof(long), typeof(long?), typeof(IReadOnlyList<WriteModel<BsonDocument>>), typeof(IEnumerable<BulkWriteUpsert>));
            Param(acknowledgedCtor, 5).WriteState.Should().Be(NullabilityState.NotNull);
            Param(acknowledgedCtor, 6).WriteState.Should().Be(NullabilityState.NotNull);
            Property(acknowledged, nameof(BulkWriteResult.Upserts)).ReadState.Should().Be(NullabilityState.NotNull);

            var unacknowledged = typeof(BulkWriteResult<BsonDocument>.Unacknowledged);
            Param(Constructor(unacknowledged, typeof(int), typeof(IReadOnlyList<WriteModel<BsonDocument>>)), 1).WriteState.Should().Be(NullabilityState.NotNull);
            // the Unacknowledged getter throws instead of returning null, so it stays non-null
            Property(unacknowledged, nameof(BulkWriteResult.Upserts)).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void BulkWriteResult_behavior_should_be_unchanged()
        {
            var requests = new[] { new InsertOneModel<BsonDocument>(new BsonDocument("_id", 1)) };

            var acknowledged = new BulkWriteResult<BsonDocument>.Acknowledged(1, 0, 0, 1, null, requests, new[] { new BulkWriteUpsert(0, 1) });
            acknowledged.IsAcknowledged.Should().BeTrue();
            acknowledged.IsModifiedCountAvailable.Should().BeFalse();
            Record.Exception(() => acknowledged.ModifiedCount).Should().BeOfType<NotSupportedException>();
            acknowledged.Upserts.Should().HaveCount(1);
            acknowledged.ProcessedRequests.Should().BeSameAs(requests);
            AssertThrowsArgumentNull("source", () => new BulkWriteResult<BsonDocument>.Acknowledged(1, 0, 0, 1, 0, requests, null));

            var unacknowledged = new BulkWriteResult<BsonDocument>.Unacknowledged(1, requests);
            unacknowledged.IsAcknowledged.Should().BeFalse();
            unacknowledged.RequestCount.Should().Be(1);
            unacknowledged.ProcessedRequests.Should().BeSameAs(requests);
            Record.Exception(() => unacknowledged.Upserts).Should().BeOfType<NotSupportedException>();
            Record.Exception(() => unacknowledged.DeletedCount).Should().BeOfType<NotSupportedException>();
            Record.Exception(() => unacknowledged.InsertedCount).Should().BeOfType<NotSupportedException>();
            Record.Exception(() => unacknowledged.MatchedCount).Should().BeOfType<NotSupportedException>();
            Record.Exception(() => unacknowledged.ModifiedCount).Should().BeOfType<NotSupportedException>();
            Record.Exception(() => unacknowledged.IsModifiedCountAvailable).Should().BeOfType<NotSupportedException>();

            // processedRequests is unguarded (every creator passes a list); a null is stored as before
            new BulkWriteResult<BsonDocument>.Unacknowledged(0, null).ProcessedRequests.Should().BeNull();
        }

        // ---- InsertOneResult / InsertManyResult ----

        [Fact]
        public void InsertOneResult_InsertedId_should_be_nullable()
        {
            Property(typeof(InsertOneResult), nameof(InsertOneResult.InsertedId)).ReadState.Should().Be(NullabilityState.Nullable);
            Property(typeof(InsertOneResult.Acknowledged), nameof(InsertOneResult.InsertedId)).ReadState.Should().Be(NullabilityState.Nullable);
            Property(typeof(InsertOneResult.Unacknowledged), nameof(InsertOneResult.InsertedId)).ReadState.Should().Be(NullabilityState.Nullable);
            Param(Constructor(typeof(InsertOneResult.Acknowledged), typeof(object)), 0).WriteState.Should().Be(NullabilityState.Nullable);
            Property(typeof(InsertOneResult.Unacknowledged), nameof(InsertOneResult.Unacknowledged.Instance)).ReadState.Should().Be(NullabilityState.NotNull);

            // GetDocumentId returns null when the serializer is not an IBsonIdProvider (or the document has no id)
            var requests = new[] { new InsertOneModel<int>(5) };
            var bulkWriteResult = new BulkWriteResult<int>.Acknowledged(1, 0, 0, 1, 0, requests, new List<BulkWriteUpsert>());
            var result = InsertOneResult.FromBulkWriteResult(bulkWriteResult, Int32Serializer.Instance);
            result.IsAcknowledged.Should().BeTrue();
            result.InsertedId.Should().BeNull();

            InsertOneResult.Unacknowledged.Instance.IsAcknowledged.Should().BeFalse();
            Record.Exception(() => InsertOneResult.Unacknowledged.Instance.InsertedId).Should().BeOfType<NotSupportedException>();
            new InsertOneResult.Acknowledged(null).InsertedId.Should().BeNull();
        }

        [Fact]
        public void InsertManyResult_InsertedIds_should_be_non_null_with_nullable_values()
        {
            var insertedIds = Property(typeof(InsertManyResult), nameof(InsertManyResult.InsertedIds));
            insertedIds.ReadState.Should().Be(NullabilityState.NotNull);
            insertedIds.GenericTypeArguments[1].ReadState.Should().Be(NullabilityState.Nullable);
            Property(typeof(InsertManyResult.Unacknowledged), nameof(InsertManyResult.InsertedIds)).ReadState.Should().Be(NullabilityState.NotNull);
            var ctorParam = Param(Constructor(typeof(InsertManyResult.Acknowledged), typeof(IReadOnlyDictionary<int, object>)), 0);
            ctorParam.WriteState.Should().Be(NullabilityState.NotNull);
            ctorParam.GenericTypeArguments[1].WriteState.Should().Be(NullabilityState.Nullable);

            var requests = new[] { new InsertOneModel<int>(5), new InsertOneModel<int>(6) };
            var bulkWriteResult = new BulkWriteResult<int>.Acknowledged(2, 0, 0, 2, 0, requests, new List<BulkWriteUpsert>());
            var result = InsertManyResult.FromBulkWriteResult(bulkWriteResult, Int32Serializer.Instance);
            result.InsertedIds.Should().HaveCount(2);
            result.InsertedIds[0].Should().BeNull();

            AssertThrowsArgumentNull("insertedIds", () => new InsertManyResult.Acknowledged(null));
            Record.Exception(() => InsertManyResult.Unacknowledged.Instance.InsertedIds).Should().BeOfType<NotSupportedException>();
        }

        // ---- DeleteResult ----

        [Fact]
        public void DeleteResult_behavior_should_be_unchanged()
        {
            Property(typeof(DeleteResult.Unacknowledged), nameof(DeleteResult.Unacknowledged.Instance)).ReadState.Should().Be(NullabilityState.NotNull);
            var fromCore = Method(typeof(DeleteResult), "FromCore", typeof(BulkWriteResult));
            Param(fromCore, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Return(fromCore).ReadState.Should().Be(NullabilityState.NotNull);

            new DeleteResult.Acknowledged(2).DeletedCount.Should().Be(2);
            DeleteResult.Unacknowledged.Instance.IsAcknowledged.Should().BeFalse();
            Record.Exception(() => DeleteResult.Unacknowledged.Instance.DeletedCount).Should().BeOfType<NotSupportedException>();
        }

        // ---- UpdateResult / ReplaceOneResult ----

        [Theory]
        [InlineData(typeof(UpdateResult), typeof(UpdateResult.Acknowledged), typeof(UpdateResult.Unacknowledged))]
        [InlineData(typeof(ReplaceOneResult), typeof(ReplaceOneResult.Acknowledged), typeof(ReplaceOneResult.Unacknowledged))]
        public void UpsertedId_should_be_nullable(Type type, Type acknowledged, Type unacknowledged)
        {
            Property(type, "UpsertedId").ReadState.Should().Be(NullabilityState.Nullable);
            Property(acknowledged, "UpsertedId").ReadState.Should().Be(NullabilityState.Nullable);
            Property(unacknowledged, "UpsertedId").ReadState.Should().Be(NullabilityState.Nullable);
            Param(Constructor(acknowledged, typeof(long), typeof(long?), typeof(BsonValue)), 2).WriteState.Should().Be(NullabilityState.Nullable);
            Property(unacknowledged, "Instance").ReadState.Should().Be(NullabilityState.NotNull);
            var fromCore = Method(type, "FromCore", typeof(BulkWriteResult));
            Param(fromCore, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Return(fromCore).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void UpdateResult_and_ReplaceOneResult_behavior_should_be_unchanged()
        {
            var requests = new[] { new InsertOneModel<BsonDocument>(new BsonDocument("_id", 1)) };
            var noUpsert = new BulkWriteResult<BsonDocument>.Acknowledged(1, 1, 0, 0, 1, requests, new List<BulkWriteUpsert>());
            var oneUpsert = new BulkWriteResult<BsonDocument>.Acknowledged(1, 0, 0, 0, 0, requests, new[] { new BulkWriteUpsert(0, 42) });
            var unacknowledged = new BulkWriteResult<BsonDocument>.Unacknowledged(1, requests);

            UpdateResult.FromCore(noUpsert).UpsertedId.Should().BeNull();
            UpdateResult.FromCore(oneUpsert).UpsertedId.Should().Be((BsonValue)42);
            ReplaceOneResult.FromCore(noUpsert).UpsertedId.Should().BeNull();
            ReplaceOneResult.FromCore(oneUpsert).UpsertedId.Should().Be((BsonValue)42);

            var updateUnacknowledged = UpdateResult.FromCore(unacknowledged);
            updateUnacknowledged.Should().BeSameAs(UpdateResult.Unacknowledged.Instance);
            updateUnacknowledged.IsModifiedCountAvailable.Should().BeFalse();
            Record.Exception(() => updateUnacknowledged.UpsertedId).Should().BeOfType<NotSupportedException>();
            Record.Exception(() => updateUnacknowledged.MatchedCount).Should().BeOfType<NotSupportedException>();
            var replaceUnacknowledged = ReplaceOneResult.FromCore(unacknowledged);
            replaceUnacknowledged.Should().BeSameAs(ReplaceOneResult.Unacknowledged.Instance);
            Record.Exception(() => replaceUnacknowledged.UpsertedId).Should().BeOfType<NotSupportedException>();

            new UpdateResult.Acknowledged(1, null, null).UpsertedId.Should().BeNull();
            new ReplaceOneResult.Acknowledged(1, null, null).UpsertedId.Should().BeNull();
        }

        // ---- MongoWriteException ----

        [Fact]
        public void MongoWriteException_WriteError_and_WriteConcernError_should_be_nullable()
        {
            var type = typeof(MongoWriteException);
            Property(type, nameof(MongoWriteException.WriteError)).ReadState.Should().Be(NullabilityState.Nullable);
            Property(type, nameof(MongoWriteException.WriteConcernError)).ReadState.Should().Be(NullabilityState.Nullable);
            var ctor = Constructor(type, typeof(ConnectionId), typeof(WriteError), typeof(WriteConcernError), typeof(Exception));
            Param(ctor, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).WriteState.Should().Be(NullabilityState.Nullable);
            Param(ctor, 2).WriteState.Should().Be(NullabilityState.Nullable);
            Param(ctor, 3).WriteState.Should().Be(NullabilityState.Nullable);
            var fromBulkWriteException = Method(type, "FromBulkWriteException", typeof(MongoBulkWriteException));
            Param(fromBulkWriteException, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Return(fromBulkWriteException).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void MongoWriteException_FromBulkWriteException_should_leave_WriteError_null_for_a_write_concern_error_only()
        {
            var writeConcernError = new WriteConcernError(64, "WriteConcernFailed", "timeout", null, new[] { "RetryableWriteError" });
            var bulkWriteException = CreateBulkWriteException(new List<BulkWriteError>(), writeConcernError);

            var exception = MongoWriteException.FromBulkWriteException(bulkWriteException);

            exception.WriteError.Should().BeNull();
            exception.WriteConcernError.Should().BeSameAs(writeConcernError);
            exception.HasErrorLabel("RetryableWriteError").Should().BeTrue();
            exception.InnerException.Should().BeSameAs(bulkWriteException);
            exception.Message.Should().Be("A write operation resulted in an error. WriteConcernError: { Code : \"64\", CodeName : \"WriteConcernFailed\", Message : \"timeout\", ErrorLabels : [ \"RetryableWriteError\" ] }.");
        }

        [Fact]
        public void MongoWriteException_FromBulkWriteException_should_leave_WriteConcernError_null_for_a_write_error_only()
        {
            var writeError = new BulkWriteError(0, ServerErrorCategory.DuplicateKey, 11000, "dup", null);
            var bulkWriteException = CreateBulkWriteException(new[] { writeError }, null);

            var exception = MongoWriteException.FromBulkWriteException(bulkWriteException);

            exception.WriteError.Should().BeSameAs(writeError);
            exception.WriteError.Category.Should().Be(ServerErrorCategory.DuplicateKey);
            exception.WriteConcernError.Should().BeNull();
            new MongoWriteException(__connectionId, null, null, null).Message.Should().Be("A write operation resulted in an error.");
        }

        // ---- MongoBulkWriteException / MongoBulkWriteException<TDocument> ----

        [Fact]
        public void MongoBulkWriteException_should_have_a_nullable_write_concern_error_and_non_null_lists()
        {
            var baseType = typeof(MongoBulkWriteException);
            var baseCtor = Constructor(baseType, typeof(ConnectionId), typeof(IEnumerable<BulkWriteError>), typeof(WriteConcernError));
            Param(baseCtor, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(baseCtor, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Param(baseCtor, 1).GenericTypeArguments[0].WriteState.Should().Be(NullabilityState.NotNull);
            Param(baseCtor, 2).WriteState.Should().Be(NullabilityState.Nullable);
            Property(baseType, nameof(MongoBulkWriteException.WriteConcernError)).ReadState.Should().Be(NullabilityState.Nullable);
            var writeErrors = Property(baseType, nameof(MongoBulkWriteException.WriteErrors));
            writeErrors.ReadState.Should().Be(NullabilityState.NotNull);
            writeErrors.GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull);

            var type = typeof(MongoBulkWriteException<BsonDocument>);
            var ctor = Constructor(type, typeof(ConnectionId), typeof(BulkWriteResult<BsonDocument>), typeof(IEnumerable<BulkWriteError>), typeof(WriteConcernError), typeof(IEnumerable<WriteModel<BsonDocument>>));
            Param(ctor, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 2).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 3).WriteState.Should().Be(NullabilityState.Nullable);
            Param(ctor, 4).WriteState.Should().Be(NullabilityState.NotNull);
            Property(type, nameof(MongoBulkWriteException<BsonDocument>.Result)).ReadState.Should().Be(NullabilityState.NotNull);
            var unprocessedRequests = Property(type, nameof(MongoBulkWriteException<BsonDocument>.UnprocessedRequests));
            unprocessedRequests.ReadState.Should().Be(NullabilityState.NotNull);
            unprocessedRequests.GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull);
            var fromCore = Method(type, "FromCore", typeof(MongoBulkWriteOperationException));
            Param(fromCore, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Return(fromCore).ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(type, "FromCore", typeof(MongoBulkWriteOperationException), typeof(IReadOnlyList<WriteModel<BsonDocument>>))).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void MongoBulkWriteException_behavior_should_be_unchanged()
        {
            var exception = CreateBulkWriteException(new[] { new BulkWriteError(0, ServerErrorCategory.DuplicateKey, 11000, "dup", null) }, null);
            exception.WriteConcernError.Should().BeNull();
            exception.WriteErrors.Should().HaveCount(1);
            exception.ErrorLabels.Should().BeEmpty();
            exception.Result.Should().NotBeNull();
            exception.UnprocessedRequests.Should().BeEmpty();

            var result = new BulkWriteResult<BsonDocument>.Unacknowledged(0, new List<WriteModel<BsonDocument>>());
            // writeErrors and unprocessedRequests are copied with ToList, which throws for null
            AssertThrowsArgumentNull("source", () => new MongoBulkWriteException<BsonDocument>(__connectionId, result, null, null, new List<WriteModel<BsonDocument>>()));
            AssertThrowsArgumentNull("source", () => new MongoBulkWriteException<BsonDocument>(__connectionId, result, new List<BulkWriteError>(), null, null));
            // result is unguarded (both creators pass a converted result); a null is stored as before
            new MongoBulkWriteException<BsonDocument>(__connectionId, null, new List<BulkWriteError>(), null, new List<WriteModel<BsonDocument>>()).Result.Should().BeNull();
        }

        // ---- Client bulk write: BulkWriteModel and the six BulkWrite*Model<TDocument> ----

        private static readonly CollectionNamespace __namespace = CollectionNamespace.FromFullName("db.coll");

        private static void AssertParams(ConstructorInfo ctor, NullabilityState[] states)
        {
            for (var i = 0; i < states.Length; i++)
            {
                if (states[i] != NullabilityState.Unknown) // Unknown skips a parameter: a bare TDocument (TFM-variable) or a value type such as bool isUpsert (not asserted)
                {
                    Param(ctor, i).WriteState.Should().Be(states[i], $"{ctor.DeclaringType.Name} parameter {ctor.GetParameters()[i].Name}");
                }
            }
        }

        [Fact]
        public void BulkWriteModel_should_have_a_guarded_non_null_namespace()
        {
            var type = typeof(BulkWriteModel);
            Param(Constructor(type, typeof(CollectionNamespace)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Property(type, "Namespace").ReadState.Should().Be(NullabilityState.NotNull);
            var render = Method(type, "Render", typeof(RenderArgs<BsonDocument>), typeof(BsonSerializationContext), typeof(IBulkWriteModelRenderer));
            Param(render, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Param(render, 2).WriteState.Should().Be(NullabilityState.NotNull);

            AssertThrowsArgumentNull("collectionNamespace", () => new BulkWriteDeleteOneModel<BsonDocument>((CollectionNamespace)null, Filter()));
            AssertThrowsArgumentNull("fullName", () => new BulkWriteDeleteOneModel<BsonDocument>((string)null, Filter()));
            new BulkWriteDeleteOneModel<BsonDocument>("db.coll", Filter()).Namespace.Should().Be(__namespace);
        }

        [Fact]
        public void BulkWriteInsertOneModel_should_have_a_non_null_namespace_and_an_unguarded_document()
        {
            var type = typeof(BulkWriteInsertOneModel<BsonDocument>);
            Param(Constructor(type, typeof(string), typeof(BsonDocument)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(Constructor(type, typeof(CollectionNamespace), typeof(BsonDocument)), 0).WriteState.Should().Be(NullabilityState.NotNull);

            // Document is a bare TDocument (reflection reports a bare type parameter as Unknown on some TFMs, so only behavior is pinned)
            new BulkWriteInsertOneModel<BsonDocument>("db.coll", null).Document.Should().BeNull();
            new BulkWriteInsertOneModel<BsonDocument>(__namespace, null).Document.Should().BeNull();
        }

        [Theory]
        [InlineData(typeof(BulkWriteDeleteOneModel<BsonDocument>))]
        [InlineData(typeof(BulkWriteDeleteManyModel<BsonDocument>))]
        public void BulkWrite_delete_models_should_have_a_guarded_filter_and_nullable_options(Type type)
        {
            var states = new[] { NullabilityState.NotNull, NullabilityState.NotNull, NullabilityState.Nullable, NullabilityState.Nullable };
            AssertParams(Constructor(type, typeof(string), typeof(FilterDefinition<BsonDocument>), typeof(Collation), typeof(BsonValue)), states);
            AssertParams(Constructor(type, typeof(CollectionNamespace), typeof(FilterDefinition<BsonDocument>), typeof(Collation), typeof(BsonValue)), states);
            Property(type, "Filter").ReadState.Should().Be(NullabilityState.NotNull);
            AssertReadWrite(type, "Collation", NullabilityState.Nullable);
            AssertReadWrite(type, "Hint", NullabilityState.Nullable);
        }

        [Fact]
        public void BulkWrite_delete_models_behavior_should_be_unchanged()
        {
            AssertThrowsArgumentNull("filter", () => new BulkWriteDeleteOneModel<BsonDocument>("db.coll", null));
            AssertThrowsArgumentNull("filter", () => new BulkWriteDeleteManyModel<BsonDocument>(__namespace, null));

            var deleteOne = new BulkWriteDeleteOneModel<BsonDocument>("db.coll", Filter());
            deleteOne.Collation.Should().BeNull();
            deleteOne.Hint.Should().BeNull();
            new BulkWriteDeleteOneModel<BsonDocument>(__namespace, Filter(), new Collation("en"), "x_1") { Hint = null }.Hint.Should().BeNull();

            var deleteMany = new BulkWriteDeleteManyModel<BsonDocument>(__namespace, Filter());
            deleteMany.Collation.Should().BeNull();
            deleteMany.Hint.Should().BeNull();
            new BulkWriteDeleteManyModel<BsonDocument>("db.coll", Filter(), collation: null, hint: null).Filter.Should().NotBeNull();
        }

        [Fact]
        public void BulkWriteUpdateOneModel_should_have_a_guarded_filter_and_update_and_nullable_options()
        {
            var type = typeof(BulkWriteUpdateOneModel<BsonDocument>);
            var f = typeof(FilterDefinition<BsonDocument>);
            var u = typeof(UpdateDefinition<BsonDocument>);
            var s = typeof(SortDefinition<BsonDocument>);
            var a = typeof(IEnumerable<ArrayFilterDefinition>);
            var withoutSort = new[] { NullabilityState.NotNull, NullabilityState.NotNull, NullabilityState.NotNull, NullabilityState.Nullable, NullabilityState.Nullable, NullabilityState.Unknown, NullabilityState.Nullable };
            var withSort = new[] { NullabilityState.NotNull, NullabilityState.NotNull, NullabilityState.NotNull, NullabilityState.Nullable, NullabilityState.Nullable, NullabilityState.Nullable, NullabilityState.Unknown, NullabilityState.Nullable };
            AssertParams(Constructor(type, typeof(string), f, u, typeof(Collation), typeof(BsonValue), typeof(bool), a), withoutSort);
            AssertParams(Constructor(type, typeof(CollectionNamespace), f, u, typeof(Collation), typeof(BsonValue), typeof(bool), a), withoutSort);
            AssertParams(Constructor(type, typeof(string), f, u, s, typeof(Collation), typeof(BsonValue), typeof(bool), a), withSort);
            AssertParams(Constructor(type, typeof(CollectionNamespace), f, u, s, typeof(Collation), typeof(BsonValue), typeof(bool), a), withSort);
            AssertParams(Constructor(type, typeof(CollectionNamespace), f, u, typeof(Collation), typeof(BsonValue), typeof(bool), a, s), withoutSort.Concat(new[] { NullabilityState.Nullable }).ToArray());

            // Filter and Update have unguarded init accessors but are required (the constructor guards them and the renderer dereferences them)
            AssertReadWrite(type, "Filter", NullabilityState.NotNull);
            AssertReadWrite(type, "Update", NullabilityState.NotNull);
            AssertReadWrite(type, "ArrayFilters", NullabilityState.Nullable);
            Property(type, "ArrayFilters").GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull);
            AssertReadWrite(type, "Collation", NullabilityState.Nullable);
            AssertReadWrite(type, "Hint", NullabilityState.Nullable);
            AssertReadWrite(type, "Sort", NullabilityState.Nullable);
        }

        [Fact]
        public void BulkWriteUpdateOneModel_behavior_should_be_unchanged()
        {
            AssertThrowsArgumentNull("filter", () => new BulkWriteUpdateOneModel<BsonDocument>("db.coll", null, Update()));
            AssertThrowsArgumentNull("update", () => new BulkWriteUpdateOneModel<BsonDocument>(__namespace, Filter(), null));
            AssertThrowsArgumentNull("filter", () => new BulkWriteUpdateOneModel<BsonDocument>(__namespace, null, Update(), (SortDefinition<BsonDocument>)null));

            foreach (var model in new[]
            {
                new BulkWriteUpdateOneModel<BsonDocument>("db.coll", Filter(), Update()),
                new BulkWriteUpdateOneModel<BsonDocument>(__namespace, Filter(), Update()),
                new BulkWriteUpdateOneModel<BsonDocument>("db.coll", Filter(), Update(), (SortDefinition<BsonDocument>)null),
                new BulkWriteUpdateOneModel<BsonDocument>(__namespace, Filter(), Update(), (SortDefinition<BsonDocument>)null)
            })
            {
                model.ArrayFilters.Should().BeNull();
                model.Collation.Should().BeNull();
                model.Hint.Should().BeNull();
                model.Sort.Should().BeNull();
                model.IsUpsert.Should().BeFalse();
            }

            // the init accessors are unguarded: a null is stored as before
            new BulkWriteUpdateOneModel<BsonDocument>(__namespace, Filter(), Update()) { Filter = null }.Filter.Should().BeNull();
            new BulkWriteUpdateOneModel<BsonDocument>(__namespace, Filter(), Update(), isUpsert: true) { Sort = null, ArrayFilters = null }.IsUpsert.Should().BeTrue();
        }

        [Fact]
        public void BulkWriteUpdateManyModel_should_have_a_guarded_filter_and_update_and_nullable_options()
        {
            var type = typeof(BulkWriteUpdateManyModel<BsonDocument>);
            var f = typeof(FilterDefinition<BsonDocument>);
            var u = typeof(UpdateDefinition<BsonDocument>);
            var a = typeof(IEnumerable<ArrayFilterDefinition>);
            var states = new[] { NullabilityState.NotNull, NullabilityState.NotNull, NullabilityState.NotNull, NullabilityState.Nullable, NullabilityState.Nullable, NullabilityState.Unknown, NullabilityState.Nullable };
            AssertParams(Constructor(type, typeof(string), f, u, typeof(Collation), typeof(BsonValue), typeof(bool), a), states);
            AssertParams(Constructor(type, typeof(CollectionNamespace), f, u, typeof(Collation), typeof(BsonValue), typeof(bool), a), states);
            Property(type, "Filter").ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, "Update").ReadState.Should().Be(NullabilityState.NotNull);
            AssertReadWrite(type, "ArrayFilters", NullabilityState.Nullable);
            Property(type, "ArrayFilters").GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull);
            AssertReadWrite(type, "Collation", NullabilityState.Nullable);
            AssertReadWrite(type, "Hint", NullabilityState.Nullable);
        }

        [Fact]
        public void BulkWriteUpdateManyModel_behavior_should_be_unchanged()
        {
            AssertThrowsArgumentNull("filter", () => new BulkWriteUpdateManyModel<BsonDocument>("db.coll", null, Update()));
            AssertThrowsArgumentNull("update", () => new BulkWriteUpdateManyModel<BsonDocument>(__namespace, Filter(), null));

            var model = new BulkWriteUpdateManyModel<BsonDocument>("db.coll", Filter(), Update());
            model.ArrayFilters.Should().BeNull();
            model.Collation.Should().BeNull();
            model.Hint.Should().BeNull();
            model.IsUpsert.Should().BeFalse();
            new BulkWriteUpdateManyModel<BsonDocument>(__namespace, Filter(), Update(), arrayFilters: new List<ArrayFilterDefinition>()) { ArrayFilters = null }.ArrayFilters.Should().BeNull();
        }

        [Fact]
        public void BulkWriteReplaceOneModel_should_have_a_guarded_filter_an_unguarded_replacement_and_nullable_options()
        {
            var type = typeof(BulkWriteReplaceOneModel<BsonDocument>);
            var f = typeof(FilterDefinition<BsonDocument>);
            var d = typeof(BsonDocument);
            var s = typeof(SortDefinition<BsonDocument>);
            var withoutSort = new[] { NullabilityState.NotNull, NullabilityState.NotNull, NullabilityState.Unknown, NullabilityState.Nullable, NullabilityState.Nullable, NullabilityState.Unknown };
            var withSort = new[] { NullabilityState.NotNull, NullabilityState.NotNull, NullabilityState.Unknown, NullabilityState.Nullable, NullabilityState.Nullable, NullabilityState.Nullable, NullabilityState.Unknown };
            AssertParams(Constructor(type, typeof(string), f, d, typeof(Collation), typeof(BsonValue), typeof(bool)), withoutSort);
            AssertParams(Constructor(type, typeof(CollectionNamespace), f, d, typeof(Collation), typeof(BsonValue), typeof(bool)), withoutSort);
            AssertParams(Constructor(type, typeof(string), f, d, s, typeof(Collation), typeof(BsonValue), typeof(bool)), withSort);
            AssertParams(Constructor(type, typeof(CollectionNamespace), f, d, s, typeof(Collation), typeof(BsonValue), typeof(bool)), withSort);
            AssertParams(Constructor(type, typeof(CollectionNamespace), f, d, typeof(Collation), typeof(BsonValue), typeof(bool), s), withoutSort.Concat(new[] { NullabilityState.Nullable }).ToArray());
            Property(type, "Filter").ReadState.Should().Be(NullabilityState.NotNull);
            AssertReadWrite(type, "Collation", NullabilityState.Nullable);
            AssertReadWrite(type, "Hint", NullabilityState.Nullable);
            AssertReadWrite(type, "Sort", NullabilityState.Nullable);
        }

        [Fact]
        public void BulkWriteReplaceOneModel_behavior_should_be_unchanged()
        {
            AssertThrowsArgumentNull("filter", () => new BulkWriteReplaceOneModel<BsonDocument>("db.coll", null, new BsonDocument()));
            AssertThrowsArgumentNull("filter", () => new BulkWriteReplaceOneModel<BsonDocument>(__namespace, null, new BsonDocument(), (SortDefinition<BsonDocument>)null));

            foreach (var model in new[]
            {
                new BulkWriteReplaceOneModel<BsonDocument>("db.coll", Filter(), new BsonDocument()),
                new BulkWriteReplaceOneModel<BsonDocument>(__namespace, Filter(), new BsonDocument()),
                new BulkWriteReplaceOneModel<BsonDocument>("db.coll", Filter(), new BsonDocument(), (SortDefinition<BsonDocument>)null),
                new BulkWriteReplaceOneModel<BsonDocument>(__namespace, Filter(), new BsonDocument(), (SortDefinition<BsonDocument>)null)
            })
            {
                model.Collation.Should().BeNull();
                model.Hint.Should().BeNull();
                model.Sort.Should().BeNull();
                model.IsUpsert.Should().BeFalse();
            }

            // the replacement is unguarded (ReplacementValidator only rejects non-document BsonValues)
            new BulkWriteReplaceOneModel<BsonDocument>(__namespace, Filter(), null).Replacement.Should().BeNull();
        }

        // ---- Client bulk write results ----

        [Fact]
        public void BulkWrite_individual_results_should_have_nullable_ids()
        {
            AssertReadWrite(typeof(BulkWriteInsertOneResult), "DocumentId", NullabilityState.Nullable);
            AssertReadWrite(typeof(BulkWriteUpdateResult), "UpsertedId", NullabilityState.Nullable);

            new BulkWriteInsertOneResult().DocumentId.Should().BeNull();
            new BulkWriteUpdateResult { MatchedCount = 1, ModifiedCount = 1 }.UpsertedId.Should().BeNull();
            new BulkWriteDeleteResult().DeletedCount.Should().Be(0);
            // the creator stores SetDocumentIdIfMissing, which returns null when the serializer is not an IBsonIdProvider
            Int32Serializer.Instance.SetDocumentIdIfMissing(null, 1).Should().BeNull();
        }

        [Fact]
        public void ClientBulkWriteResult_dictionaries_should_be_non_null()
        {
            var type = typeof(ClientBulkWriteResult);
            foreach (var name in new[] { "InsertResults", "UpdateResults", "DeleteResults" })
            {
                AssertReadWrite(type, name, NullabilityState.NotNull);
                Property(type, name).GenericTypeArguments[1].ReadState.Should().Be(NullabilityState.NotNull);
            }
        }

        [Fact]
        public void ClientBulkWriteResult_behavior_should_be_unchanged()
        {
            var unacknowledged = new ClientBulkWriteResult { Acknowledged = false };
            unacknowledged.Acknowledged.Should().BeFalse();
            Record.Exception(() => unacknowledged.InsertedCount).Should().BeOfType<NotSupportedException>();
            Record.Exception(() => unacknowledged.DeleteResults).Should().BeOfType<NotSupportedException>().Which.Message.Should().Contain("DeleteResults");
            Record.Exception(() => unacknowledged.InsertResults).Should().BeOfType<NotSupportedException>();
            Record.Exception(() => unacknowledged.UpdateResults).Should().BeOfType<NotSupportedException>();

            // the product creator always sets the three dictionaries on an acknowledged result (empty without VerboseResult)
            var insertResults = new Dictionary<int, BulkWriteInsertOneResult>();
            var acknowledged = new ClientBulkWriteResult
            {
                Acknowledged = true,
                InsertedCount = 1,
                InsertResults = insertResults,
                UpdateResults = new Dictionary<int, BulkWriteUpdateResult>(),
                DeleteResults = new Dictionary<int, BulkWriteDeleteResult>()
            };
            acknowledged.InsertedCount.Should().Be(1);
            acknowledged.InsertResults.Should().BeSameAs(insertResults);

            // a hand-built acknowledged result that omits them returns null as before (the hybrid invariant's exception)
            var handBuilt = new ClientBulkWriteResult { Acknowledged = true };
            handBuilt.InsertResults.Should().BeNull();
            handBuilt.UpdateResults.Should().BeNull();
            handBuilt.DeleteResults.Should().BeNull();
        }

        // ---- ClientBulkWriteOptions ----

        [Fact]
        public void ClientBulkWriteOptions_optional_members_should_be_nullable()
        {
            var type = typeof(ClientBulkWriteOptions);
            AssertReadWrite(type, "Comment", NullabilityState.Nullable);
            AssertReadWrite(type, "Let", NullabilityState.Nullable);
            AssertReadWrite(type, "WriteConcern", NullabilityState.Nullable);
            var ctor = Constructor(type, typeof(bool), typeof(bool?), typeof(bool), typeof(WriteConcern), typeof(BsonDocument), typeof(BsonValue));
            Param(ctor, 3).WriteState.Should().Be(NullabilityState.Nullable);
            Param(ctor, 4).WriteState.Should().Be(NullabilityState.Nullable);
            Param(ctor, 5).WriteState.Should().Be(NullabilityState.Nullable);
        }

        [Fact]
        public void ClientBulkWriteOptions_behavior_should_be_unchanged()
        {
            var defaults = new ClientBulkWriteOptions();
            defaults.IsOrdered.Should().BeTrue();
            defaults.VerboseResult.Should().BeFalse();
            defaults.BypassDocumentValidation.Should().NotHaveValue();
            defaults.Comment.Should().BeNull();
            defaults.Let.Should().BeNull();
            defaults.WriteConcern.Should().BeNull();

            var explicitNulls = new ClientBulkWriteOptions(false, null, true, null, null, null);
            explicitNulls.IsOrdered.Should().BeFalse();
            explicitNulls.VerboseResult.Should().BeTrue();
            explicitNulls.Comment.Should().BeNull();
            explicitNulls.Let.Should().BeNull();
            explicitNulls.WriteConcern.Should().BeNull();

            var values = new ClientBulkWriteOptions(true, true, false, WriteConcern.WMajority, new BsonDocument("x", 1), "c") { Comment = null };
            values.WriteConcern.Should().Be(WriteConcern.WMajority);
            values.Comment.Should().BeNull();
        }

        // ---- ClientBulkWriteException ----

        [Fact]
        public void ClientBulkWriteException_should_have_a_nullable_partial_result_and_write_concern_errors()
        {
            var type = typeof(ClientBulkWriteException);
            var ctor = Constructor(type, typeof(ConnectionId), typeof(string), typeof(IReadOnlyDictionary<int, WriteError>), typeof(ClientBulkWriteResult), typeof(IReadOnlyList<MongoWriteConcernException>), typeof(Exception));
            AssertParams(ctor, new[] { NullabilityState.NotNull, NullabilityState.Nullable, NullabilityState.NotNull, NullabilityState.Nullable, NullabilityState.Nullable, NullabilityState.Nullable });
            Param(ctor, 2).GenericTypeArguments[1].WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 4).GenericTypeArguments[0].WriteState.Should().Be(NullabilityState.NotNull);
            AssertReadWrite(type, "PartialResult", NullabilityState.Nullable);
            Property(type, "WriteConcernErrors").ReadState.Should().Be(NullabilityState.Nullable);
            Property(type, "WriteConcernErrors").GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, "WriteErrors").ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, "WriteErrors").GenericTypeArguments[1].ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void ClientBulkWriteException_behavior_should_be_unchanged()
        {
            var writeErrors = new Dictionary<int, WriteError>();
            AssertThrowsArgumentNull("connectionId", () => new ClientBulkWriteException(null, "m", writeErrors, null));

            // the first throw site passes a null partial result when no batch completed; writeConcernErrors defaults to null
            var exception = new ClientBulkWriteException(__connectionId, null, writeErrors, null);
            exception.PartialResult.Should().BeNull();
            exception.WriteConcernErrors.Should().BeNull();
            exception.WriteErrors.Should().BeSameAs(writeErrors);
            exception.ErrorLabels.Should().BeEmpty();
            exception.InnerException.Should().BeNull();

            // labels are copied from a MongoException inner exception and from each write concern error
            var inner = new MongoException("inner");
            inner.AddErrorLabel("InnerLabel");
            var writeConcernError = new MongoWriteConcernException(__connectionId, "wce", new WriteConcernResult(new BsonDocument("ok", 1)));
            writeConcernError.AddErrorLabel("ConcernLabel");
            var partialResult = new ClientBulkWriteResult { Acknowledged = false };
            var full = new ClientBulkWriteException(__connectionId, "m", writeErrors, partialResult, new[] { writeConcernError }, inner);
            full.PartialResult.Should().BeSameAs(partialResult);
            full.WriteConcernErrors.Should().ContainSingle();
            full.ErrorLabels.Should().BeEquivalentTo("InnerLabel", "ConcernLabel");
            new ClientBulkWriteException(__connectionId, "m", writeErrors, null) { PartialResult = partialResult }.PartialResult.Should().BeSameAs(partialResult);

            // writeErrors is unguarded (every throw site passes the operation's error dictionary); a null is stored as before
            new ClientBulkWriteException(__connectionId, "m", null, null).WriteErrors.Should().BeNull();
        }

        // ---- CRUD, find and change-stream options ----

#pragma warning disable CS0618 // MapReduceOptions and MapReduceOutputOptions are obsolete
        // Every reference-type option below is null until set and has an unguarded setter, so it is X? (no [DisallowNull]).
        public static IEnumerable<object[]> OptionalReferenceMembers() => new[]
        {
            new object[] { typeof(TextSearchOptions), new[] { "Language" } },
            new object[] { typeof(AggregateOptions), new[] { "Collation", "Comment", "Hint", "Let", "TranslationOptions" } },
            new object[] { typeof(BulkWriteOptions), new[] { "Comment", "Let" } },
            new object[] { typeof(CountOptions), new[] { "Collation", "Comment", "Hint" } },
            new object[] { typeof(DeleteOptions), new[] { "Collation", "Comment", "Hint", "Let" } },
            new object[] { typeof(DistinctOptions), new[] { "Collation", "Comment" } },
            new object[] { typeof(EstimatedDocumentCountOptions), new[] { "Comment" } },
            new object[] { typeof(FindOptions), new[] { "Collation", "Comment", "Hint", "Let", "Max", "Min", "TranslationOptions" } },
            new object[] { typeof(FindOptions<BsonDocument, BsonDocument>), new[] { "Collation", "Comment", "Hint", "Let", "Max", "Min", "TranslationOptions", "Projection", "Sort" } },
            new object[] { typeof(FindOptions<BsonDocument>), new[] { "Projection", "Sort" } },
            new object[] { typeof(FindOneAndDeleteOptions<BsonDocument, BsonDocument>), new[] { "Collation", "Comment", "Hint", "Let", "Projection", "Sort" } },
            new object[] { typeof(FindOneAndDeleteOptions<BsonDocument>), new[] { "Projection", "Sort" } },
            new object[] { typeof(FindOneAndReplaceOptions<BsonDocument, BsonDocument>), new[] { "Collation", "Comment", "Hint", "Let", "Projection", "Sort" } },
            new object[] { typeof(FindOneAndUpdateOptions<BsonDocument, BsonDocument>), new[] { "ArrayFilters", "Collation", "Comment", "Hint", "Let", "Projection", "Sort" } },
            new object[] { typeof(InsertManyOptions), new[] { "Comment" } },
            new object[] { typeof(InsertOneOptions), new[] { "Comment" } },
            new object[] { typeof(ReplaceOptions<BsonDocument>), new[] { "Collation", "Comment", "Hint", "Let", "Sort" } },
            new object[] { typeof(UpdateOptions<BsonDocument>), new[] { "ArrayFilters", "Collation", "Comment", "Hint", "Let", "Sort" } },
            new object[] { typeof(MapReduceOptions<BsonDocument, BsonDocument>), new[] { "Collation", "Filter", "Finalize", "OutputOptions", "ResultSerializer", "Scope", "Sort" } },
            new object[] { typeof(ChangeStreamOptions), new[] { "Collation", "Comment", "ResumeAfter", "StartAfter", "StartAtOperationTime" } },
            new object[] { typeof(ChangeStreamStageOptions), new[] { "ResumeAfter", "StartAfter", "StartAtOperationTime" } }
        };

        private static object SampleValue(Type type)
        {
            if (type == typeof(string)) { return "en"; }
            if (type == typeof(Collation)) { return new Collation("en"); }
            if (type == typeof(BsonValue)) { return (BsonValue)"x_1"; }
            if (type == typeof(BsonDocument)) { return new BsonDocument("x", 1); }
            if (type == typeof(BsonTimestamp)) { return new BsonTimestamp(1, 2); }
            if (type == typeof(BsonJavaScript)) { return new BsonJavaScript("function (k, v) { return v; }"); }
            if (type == typeof(ExpressionTranslationOptions)) { return new ExpressionTranslationOptions(); }
            if (type == typeof(SortDefinition<BsonDocument>)) { return new BsonDocumentSortDefinition<BsonDocument>(new BsonDocument("x", 1)); }
            if (type == typeof(ProjectionDefinition<BsonDocument, BsonDocument>)) { return new BsonDocumentProjectionDefinition<BsonDocument, BsonDocument>(new BsonDocument("x", 1)); }
            if (type == typeof(FilterDefinition<BsonDocument>)) { return Filter(); }
            if (type == typeof(IEnumerable<ArrayFilterDefinition>)) { return new List<ArrayFilterDefinition>(); }
            if (type == typeof(IBsonSerializer<BsonDocument>)) { return BsonDocumentSerializer.Instance; }
            if (type == typeof(MapReduceOutputOptions)) { return MapReduceOutputOptions.Inline; }
            throw new ArgumentException($"No sample value for {type}.", nameof(type));
        }

        [Theory]
        [MemberData(nameof(OptionalReferenceMembers))]
        public void Options_optional_reference_members_should_be_nullable(Type type, string[] names)
        {
            foreach (var name in names)
            {
                AssertReadWrite(type, name, NullabilityState.Nullable);
            }
        }

        [Theory]
        [MemberData(nameof(OptionalReferenceMembers))]
        public void Options_optional_reference_members_should_be_null_until_set_and_round_trip_null(Type type, string[] names)
        {
            var subject = Activator.CreateInstance(type);
            foreach (var name in names)
            {
                var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                property.GetValue(subject).Should().BeNull($"{type.Name}.{name} is unset on a fresh instance");

                var value = SampleValue(property.PropertyType);
                property.SetValue(subject, value);
                property.GetValue(subject).Should().BeSameAs(value);
                property.SetValue(subject, null); // the setter does not guard
                property.GetValue(subject).Should().BeNull($"{type.Name}.{name} accepts null");
            }
        }

        [Fact]
        public void Options_array_filters_should_have_non_null_elements()
        {
            foreach (var type in new[] { typeof(FindOneAndUpdateOptions<BsonDocument, BsonDocument>), typeof(UpdateOptions<BsonDocument>) })
            {
                Property(type, "ArrayFilters").GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull, $"{type.Name}.ArrayFilters elements");
            }
        }

        [Fact]
        public void Options_value_type_members_should_keep_their_defaults_and_guards()
        {
            new FindOptions<BsonDocument>().CursorType.Should().Be(CursorType.NonTailable);
            new FindOneAndReplaceOptions<BsonDocument>().ReturnDocument.Should().Be(ReturnDocument.Before);
            new FindOneAndUpdateOptions<BsonDocument>().ReturnDocument.Should().Be(ReturnDocument.Before);
            new FindOneAndUpdateOptions<BsonDocument>().IsUpsert.Should().BeFalse();
            new FindOneAndReplaceOptions<BsonDocument>().IsUpsert.Should().BeFalse();
            new ReplaceOptions<BsonDocument>().IsUpsert.Should().BeFalse();
            new UpdateOptions<BsonDocument>().IsUpsert.Should().BeFalse();
            new BulkWriteOptions().IsOrdered.Should().BeTrue();
            new InsertManyOptions().IsOrdered.Should().BeTrue();
            new ChangeStreamOptions().FullDocument.Should().Be(ChangeStreamFullDocumentOption.Default);
            new ChangeStreamOptions().FullDocumentBeforeChange.Should().Be(ChangeStreamFullDocumentBeforeChangeOption.Default);
            new ChangeStreamStageOptions().FullDocument.Should().Be(ChangeStreamFullDocumentOption.Default);
            new ChangeStreamStageOptions().AllChangesForCluster.Should().NotHaveValue();
            typeof(CursorType).IsEnum.Should().BeTrue();
            typeof(ReturnDocument).IsEnum.Should().BeTrue();

            // the only setter guards are on value types (int?/long?/TimeSpan?); null is allowed, out-of-range values throw
            Record.Exception(() => new AggregateOptions { BatchSize = -1 }).Should().BeOfType<ArgumentOutOfRangeException>();
            Record.Exception(() => new FindOptions { BatchSize = -1 }).Should().BeOfType<ArgumentOutOfRangeException>();
            Record.Exception(() => new CountOptions { MaxTime = TimeSpan.FromSeconds(-1) }).Should().BeOfType<ArgumentOutOfRangeException>();
            Record.Exception(() => new ChangeStreamOptions { BatchSize = 0 }).Should().BeOfType<ArgumentOutOfRangeException>();
            Record.Exception(() => new ChangeStreamOptions { MaxAwaitTime = TimeSpan.Zero }).Should().BeOfType<ArgumentOutOfRangeException>();
            new FindOneAndDeleteOptions<BsonDocument> { MaxTime = null }.MaxTime.Should().NotHaveValue();
            new AggregateOptions { BatchSize = null, MaxTime = null }.BatchSize.Should().NotHaveValue();
        }

        [Fact]
        public void ExpressionTranslationOptions_should_have_nullable_equals_and_helper_parameters()
        {
            var type = typeof(ExpressionTranslationOptions);
            Param(Method(type, "Equals", typeof(object)), 0).WriteState.Should().Be(NullabilityState.Nullable);
            Return(Method(type, "ToString")).ReadState.Should().Be(NullabilityState.NotNull);

            var addMissingOptionsFrom = Method(typeof(ExpressionTranslationOptionsExtensions), "AddMissingOptionsFrom", type, type);
            Param(addMissingOptionsFrom, 0).WriteState.Should().Be(NullabilityState.Nullable);
            Param(addMissingOptionsFrom, 1).WriteState.Should().Be(NullabilityState.Nullable);
            Return(addMissingOptionsFrom).ReadState.Should().Be(NullabilityState.Nullable);

            // AggregateOptions has an implicit conversion (not a constructor) from ExpressionTranslationOptions; it accepts null
            var implicitConversion = Method(typeof(AggregateOptions), "op_Implicit", type);
            Param(implicitConversion, 0).WriteState.Should().Be(NullabilityState.Nullable);
            Return(implicitConversion).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void ExpressionTranslationOptions_behavior_should_be_unchanged()
        {
            var subject = new ExpressionTranslationOptions();
            subject.Equals(null).Should().BeFalse();
            subject.Equals(new ExpressionTranslationOptions()).Should().BeTrue();
            subject.ToString().Should().Be("{ CompatibilityLevel = null, EnableClientSideProjections = null }");

            // AddMissingOptionsFrom returns null only when both sides are null, otherwise the non-null side or a merge
            ((ExpressionTranslationOptions)null).AddMissingOptionsFrom(null).Should().BeNull();
            ((ExpressionTranslationOptions)null).AddMissingOptionsFrom(subject).Should().BeSameAs(subject);
            subject.AddMissingOptionsFrom(null).Should().BeSameAs(subject);
            var merged = new ExpressionTranslationOptions { EnableClientSideProjections = true }.AddMissingOptionsFrom(new ExpressionTranslationOptions { CompatibilityLevel = ServerVersion.Server60 });
            merged.CompatibilityLevel.Should().Be(ServerVersion.Server60);
            merged.EnableClientSideProjections.Should().BeTrue();

            AggregateOptions fromNull = (ExpressionTranslationOptions)null;
            fromNull.Should().NotBeNull();
            fromNull.TranslationOptions.Should().BeNull();
            AggregateOptions fromValue = subject;
            fromValue.TranslationOptions.Should().BeSameAs(subject);
        }

        [Fact]
        public void MapReduceOutputOptions_should_have_a_guarded_collection_name_and_an_optional_database_name()
        {
            var type = typeof(MapReduceOutputOptions);
            Property(type, "Inline").ReadState.Should().Be(NullabilityState.NotNull);
            foreach (var name in new[] { "Merge", "Reduce", "Replace" })
            {
                var factory = Method(type, name, typeof(string), typeof(string));
                Param(factory, 0).WriteState.Should().Be(NullabilityState.NotNull, $"{name} collectionName");
                Param(factory, 1).WriteState.Should().Be(NullabilityState.Nullable, $"{name} databaseName");
                Return(factory).ReadState.Should().Be(NullabilityState.NotNull, $"{name} return");
            }

            var collectionOutput = typeof(MapReduceOutputOptions.CollectionOutput);
            var ctor = Constructor(collectionOutput, typeof(string), typeof(MapReduceOutputMode), typeof(string));
            Param(ctor, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 2).WriteState.Should().Be(NullabilityState.Nullable);
            Property(collectionOutput, "CollectionName").ReadState.Should().Be(NullabilityState.NotNull);
            Property(collectionOutput, "DatabaseName").ReadState.Should().Be(NullabilityState.Nullable);
        }

        [Fact]
        public void MapReduceOutputOptions_behavior_should_be_unchanged()
        {
            MapReduceOutputOptions.Inline.Should().BeOfType<MapReduceOutputOptions.InlineOutput>();
            AssertThrowsArgumentNull("collectionName", () => MapReduceOutputOptions.Merge(null));
            AssertThrowsArgumentNull("collectionName", () => MapReduceOutputOptions.Reduce(null, "db"));
            AssertThrowsArgumentNull("collectionName", () => MapReduceOutputOptions.Replace(null));

            var withoutDatabase = (MapReduceOutputOptions.CollectionOutput)MapReduceOutputOptions.Merge("out");
            withoutDatabase.CollectionName.Should().Be("out");
            withoutDatabase.DatabaseName.Should().BeNull();
            withoutDatabase.OutputMode.Should().Be(MapReduceOutputMode.Merge);

            var withDatabase = (MapReduceOutputOptions.CollectionOutput)MapReduceOutputOptions.Replace("out", "db");
            withDatabase.CollectionName.Should().Be("out");
            withDatabase.DatabaseName.Should().Be("db");
            withDatabase.OutputMode.Should().Be(MapReduceOutputMode.Replace);
            ((MapReduceOutputOptions.CollectionOutput)MapReduceOutputOptions.Reduce("out", null)).DatabaseName.Should().BeNull();
        }
#pragma warning restore CS0618

        // ---- Collection, view, index and listing options ----

        // Every reference-type option below is null until set and has an unguarded setter, so it is X? (no [DisallowNull]).
        public static IEnumerable<object[]> CollectionAndIndexOptionalReferenceMembers() => new[]
        {
            new object[] { typeof(CreateCollectionOptions), new[] { "ChangeStreamPreAndPostImagesOptions", "Collation", "EncryptedFields", "IndexOptionDefaults", "SerializerRegistry", "StorageEngine", "TimeSeriesOptions" } },
            new object[] { typeof(CreateCollectionOptions<BsonDocument>), new[] { "ChangeStreamPreAndPostImagesOptions", "Collation", "EncryptedFields", "IndexOptionDefaults", "SerializerRegistry", "StorageEngine", "TimeSeriesOptions", "ClusteredIndex", "DocumentSerializer", "Validator" } },
            new object[] { typeof(CreateViewOptions<BsonDocument>), new[] { "Collation", "DocumentSerializer", "SerializerRegistry" } },
            new object[] { typeof(CreateIndexOptions), new[] { "Collation", "DefaultLanguage", "LanguageOverride", "Name", "StorageEngine", "Weights" } },
            new object[] { typeof(CreateIndexOptions<BsonDocument>), new[] { "Collation", "DefaultLanguage", "LanguageOverride", "Name", "StorageEngine", "Weights", "PartialFilterExpression", "WildcardProjection" } },
            new object[] { typeof(IndexOptionDefaults), new[] { "StorageEngine" } },
            new object[] { typeof(ClusteredIndexOptions<BsonDocument>), new[] { "Name" } },
            new object[] { typeof(CreateManyIndexesOptions), new[] { "Comment", "CommitQuorum" } },
            new object[] { typeof(CreateOneIndexOptions), new[] { "CommitQuorum" } },
            new object[] { typeof(DropCollectionOptions), new[] { "EncryptedFields" } },
            new object[] { typeof(DropIndexOptions), new[] { "Comment" } },
            new object[] { typeof(ListCollectionNamesOptions), new[] { "Comment", "Filter" } },
            new object[] { typeof(ListCollectionsOptions), new[] { "Comment", "Filter" } },
            new object[] { typeof(ListDatabaseNamesOptions), new[] { "Comment", "Filter" } },
            new object[] { typeof(ListDatabasesOptions), new[] { "Comment", "Filter" } },
            new object[] { typeof(ListIndexesOptions), new[] { "Comment" } }
        };

        private static object CollectionAndIndexSampleValue(Type type)
        {
            if (type == typeof(ChangeStreamPreAndPostImagesOptions)) { return new ChangeStreamPreAndPostImagesOptions { Enabled = true }; }
            if (type == typeof(IndexOptionDefaults)) { return new IndexOptionDefaults(); }
            if (type == typeof(IBsonSerializerRegistry)) { return new BsonSerializerRegistry(); }
            if (type == typeof(TimeSeriesOptions)) { return new TimeSeriesOptions("time"); }
            if (type == typeof(ClusteredIndexOptions<BsonDocument>)) { return new ClusteredIndexOptions<BsonDocument>(); }
            if (type == typeof(ProjectionDefinition<BsonDocument>)) { return new BsonDocumentProjectionDefinition<BsonDocument>(new BsonDocument("x", 1)); }
            if (type == typeof(CreateIndexCommitQuorum)) { return CreateIndexCommitQuorum.Majority; }
            return SampleValue(type);
        }

        [Theory]
        [MemberData(nameof(CollectionAndIndexOptionalReferenceMembers))]
        public void Collection_and_index_options_optional_reference_members_should_be_nullable(Type type, string[] names)
        {
            foreach (var name in names)
            {
                AssertReadWrite(type, name, NullabilityState.Nullable);
            }
        }

        [Theory]
        [MemberData(nameof(CollectionAndIndexOptionalReferenceMembers))]
        public void Collection_and_index_options_optional_reference_members_should_be_null_until_set_and_round_trip_null(Type type, string[] names)
        {
            var subject = Activator.CreateInstance(type);
            foreach (var name in names)
            {
                var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                property.GetValue(subject).Should().BeNull($"{type.Name}.{name} is unset on a fresh instance");

                var value = CollectionAndIndexSampleValue(property.PropertyType);
                property.SetValue(subject, value);
                property.GetValue(subject).Should().BeSameAs(value);
                property.SetValue(subject, null); // the setter does not guard
                property.GetValue(subject).Should().BeNull($"{type.Name}.{name} accepts null");
            }
        }

        [Fact]
        public void Collection_and_index_options_value_type_members_should_keep_their_defaults_and_guards()
        {
            new ClusteredIndexOptions<BsonDocument>().Unique.Should().BeTrue();
            new CreateCollectionOptions().Capped.Should().NotHaveValue();
            new CreateIndexOptions().Unique.Should().NotHaveValue();
            new ListDatabasesOptions().NameOnly.Should().NotHaveValue();
            new RenameCollectionOptions().DropTarget.Should().NotHaveValue();

            // the only setter guards are on TimeSpan? (MaxTime); null is allowed, negative values throw
            Record.Exception(() => new CreateManyIndexesOptions { MaxTime = TimeSpan.FromSeconds(-1) }).Should().BeOfType<ArgumentOutOfRangeException>();
            Record.Exception(() => new CreateOneIndexOptions { MaxTime = TimeSpan.FromSeconds(-1) }).Should().BeOfType<ArgumentOutOfRangeException>();
            Record.Exception(() => new DropIndexOptions { MaxTime = TimeSpan.FromSeconds(-1) }).Should().BeOfType<ArgumentOutOfRangeException>();
            new CreateManyIndexesOptions { MaxTime = null }.MaxTime.Should().NotHaveValue();
        }

        [Fact]
        public void CreateCollectionOptions_Clone_and_CoercedFrom_should_have_non_null_clones_and_nullable_coercion()
        {
            Return(Method(typeof(CreateCollectionOptions), "Clone")).ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(typeof(CreateCollectionOptions<BsonDocument>), "Clone")).ReadState.Should().Be(NullabilityState.NotNull);

            var coercedFrom = Method(typeof(CreateCollectionOptions<BsonDocument>), "CoercedFrom", typeof(CreateCollectionOptions));
            Param(coercedFrom, 0).WriteState.Should().Be(NullabilityState.Nullable);
            Return(coercedFrom).ReadState.Should().Be(NullabilityState.Nullable);
        }

        [Fact]
        public void CreateCollectionOptions_Clone_and_CoercedFrom_behavior_should_be_unchanged()
        {
            // Clone of a fresh (all unset) instance keeps every member unset
            var emptyClone = new CreateCollectionOptions().Clone();
            emptyClone.Should().BeOfType<CreateCollectionOptions>();
            emptyClone.Collation.Should().BeNull();
            emptyClone.StorageEngine.Should().BeNull();
            var emptyGenericClone = (CreateCollectionOptions<BsonDocument>)new CreateCollectionOptions<BsonDocument>().Clone();
            emptyGenericClone.ClusteredIndex.Should().BeNull();
            emptyGenericClone.DocumentSerializer.Should().BeNull();
            emptyGenericClone.Validator.Should().BeNull();
            emptyGenericClone.TimeSeriesOptions.Should().BeNull();

            var collation = new Collation("en");
            var validator = Filter();
            var clusteredIndex = new ClusteredIndexOptions<BsonDocument>();
            var generic = new CreateCollectionOptions<BsonDocument> { Collation = collation, Validator = validator, ClusteredIndex = clusteredIndex, Capped = true };
            var genericClone = (CreateCollectionOptions<BsonDocument>)generic.Clone();
            genericClone.Should().NotBeSameAs(generic);
            genericClone.Collation.Should().BeSameAs(collation);
            genericClone.Validator.Should().BeSameAs(validator);
            genericClone.ClusteredIndex.Should().BeSameAs(clusteredIndex);
            genericClone.Capped.Should().BeTrue();

            // CoercedFrom: null in, null out; a non-generic instance is copied; a generic instance is returned as is
            CreateCollectionOptions<BsonDocument>.CoercedFrom(null).Should().BeNull();
            var coerced = CreateCollectionOptions<BsonDocument>.CoercedFrom(new CreateCollectionOptions { Collation = collation });
            coerced.Collation.Should().BeSameAs(collation);
            coerced.StorageEngine.Should().BeNull();
            coerced.Validator.Should().BeNull();
            CreateCollectionOptions<BsonDocument>.CoercedFrom(generic).Should().BeSameAs(generic);
        }

        [Fact]
        public void CreateIndexOptions_CoercedFrom_should_accept_and_return_null()
        {
            var coercedFrom = Method(typeof(CreateIndexOptions<BsonDocument>), "CoercedFrom", typeof(CreateIndexOptions));
            Param(coercedFrom, 0).WriteState.Should().Be(NullabilityState.Nullable);
            Return(coercedFrom).ReadState.Should().Be(NullabilityState.Nullable);
        }

        [Fact]
        public void CreateIndexOptions_CoercedFrom_behavior_should_be_unchanged()
        {
            CreateIndexOptions<BsonDocument>.CoercedFrom(null).Should().BeNull();
            var coerced = CreateIndexOptions<BsonDocument>.CoercedFrom(new CreateIndexOptions { Name = "x_1", Unique = true });
            coerced.Name.Should().Be("x_1");
            coerced.Unique.Should().BeTrue();
            coerced.Weights.Should().BeNull();
            coerced.PartialFilterExpression.Should().BeNull();
            var generic = new CreateIndexOptions<BsonDocument>();
            CreateIndexOptions<BsonDocument>.CoercedFrom(generic).Should().BeSameAs(generic);
        }

        [Fact]
        public void CreateIndexModel_should_have_guarded_keys_and_nullable_options()
        {
            var type = typeof(CreateIndexModel<BsonDocument>);
            var ctor = Constructor(type, typeof(IndexKeysDefinition<BsonDocument>), typeof(CreateIndexOptions));
            Param(ctor, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).WriteState.Should().Be(NullabilityState.Nullable);
            Property(type, "Keys").ReadState.Should().Be(NullabilityState.NotNull);
            // Options is CoercedFrom(options), which returns null for omitted options
            Property(type, "Options").ReadState.Should().Be(NullabilityState.Nullable);
        }

        [Fact]
        public void CreateIndexModel_behavior_should_be_unchanged()
        {
            var keys = new BsonDocumentIndexKeysDefinition<BsonDocument>(new BsonDocument("x", 1));
            AssertThrowsArgumentNull("keys", () => new CreateIndexModel<BsonDocument>(null));

            var withoutOptions = new CreateIndexModel<BsonDocument>(keys);
            withoutOptions.Keys.Should().BeSameAs(keys);
            withoutOptions.Options.Should().BeNull();
            new CreateIndexModel<BsonDocument>(keys, null).Options.Should().BeNull();

            var coerced = new CreateIndexModel<BsonDocument>(keys, new CreateIndexOptions { Name = "x_1" }).Options;
            coerced.Should().BeOfType<CreateIndexOptions<BsonDocument>>();
            coerced.Name.Should().Be("x_1");
            var generic = new CreateIndexOptions<BsonDocument>();
            new CreateIndexModel<BsonDocument>(keys, generic).Options.Should().BeSameAs(generic);
        }

        [Fact]
        public void ClusteredIndexOptions_should_have_a_defaulted_key_and_a_nullable_name()
        {
            var type = typeof(ClusteredIndexOptions<BsonDocument>);
            // Key is initialized to { _id : 1 } by the constructor and rendered unchecked
            AssertReadWrite(type, "Key", NullabilityState.NotNull);
            AssertReadWrite(type, "Name", NullabilityState.Nullable);

            var render = Method(type, "Render", typeof(IBsonSerializer<BsonDocument>), typeof(IBsonSerializerRegistry), typeof(ExpressionTranslationOptions));
            Param(render, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(render, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Param(render, 2).WriteState.Should().Be(NullabilityState.Nullable);
            Return(render).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void ClusteredIndexOptions_behavior_should_be_unchanged()
        {
            var subject = new ClusteredIndexOptions<BsonDocument>();
            subject.Key.Should().NotBeNull();
            subject.Name.Should().BeNull();
            subject.Unique.Should().BeTrue();

            var registry = BsonSerializer.SerializerRegistry;
            var rendered = subject.Render(BsonDocumentSerializer.Instance, registry, null);
            rendered.Should().Be(BsonDocument.Parse("{ key : { _id : 1 }, unique : true }"));

            subject.Name = "clustered";
            subject.Render(BsonDocumentSerializer.Instance, registry, new ExpressionTranslationOptions())["name"].Should().Be((BsonValue)"clustered");
        }

        [Fact]
        public void ChangeStreamPreAndPostImagesOptions_should_follow_the_BsonDocumentBackedClass_decisions()
        {
            var type = typeof(ChangeStreamPreAndPostImagesOptions);
            Param(Constructor(type, typeof(BsonDocument)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Property(type, "BackingDocument").ReadState.Should().Be(NullabilityState.NotNull);

            var serializerType = typeof(ChangeStreamPreAndPostImagesOptionsSerializer);
            serializerType.BaseType.Should().Be(typeof(BsonDocumentBackedClassSerializer<ChangeStreamPreAndPostImagesOptions>));
            // ClassSerializerBase<TValue> maps BSON null to C# null, so TValue is declared nullable (ChangeStreamDocumentSerializer precedent)
            BaseTypeFlag(serializerType, 1).Should().Be(2, "the serializer should derive from BsonDocumentBackedClassSerializer<ChangeStreamPreAndPostImagesOptions?>");
            Property(serializerType, "Instance").ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(serializerType, "CreateInstance", typeof(BsonDocument))).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void ChangeStreamPreAndPostImagesOptions_behavior_should_be_unchanged()
        {
            AssertThrowsArgumentNull("backingDocument", () => new ChangeStreamPreAndPostImagesOptions(null));
            var subject = new ChangeStreamPreAndPostImagesOptions();
            subject.Enabled.Should().BeFalse();
            subject.BackingDocument.Should().Be(new BsonDocument());
            subject.Enabled = true;
            subject.BackingDocument.Should().Be(new BsonDocument("enabled", true));

            var serializer = ChangeStreamPreAndPostImagesOptionsSerializer.Instance;
            using (var documentReader = new BsonDocumentReader(new BsonDocument("enabled", true)))
            {
                var deserialized = serializer.Deserialize(BsonDeserializationContext.CreateRoot(documentReader));
                deserialized.Enabled.Should().BeTrue();
            }
            subject.ToBsonDocument(serializer).Should().Be(new BsonDocument("enabled", true));

            // BSON null maps to a null instance (ClassSerializerBase)
            using var reader = new BsonDocumentReader(new BsonDocument("v", BsonNull.Value));
            reader.ReadStartDocument();
            reader.ReadName("v");
            serializer.Deserialize(BsonDeserializationContext.CreateRoot(reader)).Should().BeNull();
        }

        [Fact]
        public void IndexOptionDefaults_ToBsonDocument_should_be_non_null()
        {
            Return(Method(typeof(IndexOptionDefaults), "ToBsonDocument")).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void IndexOptionDefaults_ToBsonDocument_behavior_should_be_unchanged()
        {
            new IndexOptionDefaults().ToBsonDocument().Should().Be(new BsonDocument());
            var storageEngine = new BsonDocument("wiredTiger", new BsonDocument());
            new IndexOptionDefaults { StorageEngine = storageEngine }.ToBsonDocument().Should().Be(new BsonDocument("storageEngine", storageEngine));
        }

        // ---- Aggregation stage options and results ----

        // Every reference-type option below is null until set and has an unguarded setter, so it is X? (no [DisallowNull]).
        // The serializer type arguments (TOutput, TFrom, ...) are caller-chosen generics and stay bare (not asserted).
        public static IEnumerable<object[]> AggregationOptionalReferenceMembers() => new[]
        {
            new object[] { typeof(AggregateFacetOptions<BsonDocument>), new[] { "OutputSerializer" } },
            new object[] { typeof(AggregateGraphLookupOptions<BsonDocument, BsonDocument, BsonDocument>), new[] { "AsElementSerializer", "FromSerializer", "OutputSerializer", "RestrictSearchWithMatch" } },
            new object[] { typeof(AggregateLookupOptions<BsonDocument, BsonDocument>), new[] { "ForeignSerializer", "ResultSerializer" } },
            new object[] { typeof(AggregateUnwindOptions<BsonDocument>), new[] { "IncludeArrayIndex", "ResultSerializer" } },
            new object[] { typeof(GeoNearOptions<BsonDocument, BsonDocument>), new[] { "DistanceField", "IncludeLocs", "Key", "OutputSerializer", "Query" } },
            new object[] { typeof(MergeStageOptions<BsonDocument>), new[] { "LetVariables", "OnFieldNames", "OutputSerializer", "WhenMatchedPipeline" } }
        };

        private static object AggregationSampleValue(Type type)
        {
            if (type == typeof(FieldDefinition<BsonDocument>)) { return new StringFieldDefinition<BsonDocument>("x"); }
            if (type == typeof(IReadOnlyList<string>)) { return new[] { "x" }; }
            if (type == typeof(PipelineDefinition<BsonDocument, BsonDocument>)) { return new EmptyPipelineDefinition<BsonDocument>(); }
            return SampleValue(type);
        }

        [Theory]
        [MemberData(nameof(AggregationOptionalReferenceMembers))]
        public void Aggregation_options_optional_reference_members_should_be_nullable(Type type, string[] names)
        {
            foreach (var name in names)
            {
                AssertReadWrite(type, name, NullabilityState.Nullable);
            }
        }

        [Theory]
        [MemberData(nameof(AggregationOptionalReferenceMembers))]
        public void Aggregation_options_optional_reference_members_should_be_null_until_set_and_round_trip_null(Type type, string[] names)
        {
            var subject = Activator.CreateInstance(type);
            foreach (var name in names)
            {
                var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
                property.GetValue(subject).Should().BeNull($"{type.Name}.{name} is unset on a fresh instance");

                var value = AggregationSampleValue(property.PropertyType);
                property.SetValue(subject, value);
                property.GetValue(subject).Should().BeSameAs(value);
                property.SetValue(subject, null); // the setter does not guard
                property.GetValue(subject).Should().BeNull($"{type.Name}.{name} accepts null");
            }
        }

        [Fact]
        public void MergeStageOptions_OnFieldNames_should_have_non_null_elements()
        {
            Property(typeof(MergeStageOptions<BsonDocument>), "OnFieldNames").GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void Aggregation_options_value_type_members_should_be_unset_on_a_fresh_instance()
        {
            new AggregateGraphLookupOptions<BsonDocument, BsonDocument, BsonDocument>().MaxDepth.Should().NotHaveValue();
            new AggregateUnwindOptions<BsonDocument>().PreserveNullAndEmptyArrays.Should().NotHaveValue();
            var geoNear = new GeoNearOptions<BsonDocument, BsonDocument>();
            geoNear.DistanceMultiplier.Should().NotHaveValue();
            geoNear.MaxDistance.Should().NotHaveValue();
            geoNear.MinDistance.Should().NotHaveValue();
            geoNear.Spherical.Should().NotHaveValue();
            var merge = new MergeStageOptions<BsonDocument>();
            merge.WhenMatched.HasValue.Should().BeFalse();
            merge.WhenNotMatched.HasValue.Should().BeFalse();
            merge.WhenMatched = MergeStageWhenMatched.Pipeline;
            merge.WhenMatched.Should().Be(MergeStageWhenMatched.Pipeline);
        }

        [Fact]
        public void AggregateBucketAutoGranularity_should_have_a_guarded_non_null_value()
        {
            var type = typeof(AggregateBucketAutoGranularity);
            Param(Constructor(type, typeof(string)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Property(type, "Value").ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, "PowersOf2").ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void AggregateBucketAutoGranularity_behavior_should_be_unchanged()
        {
            AssertThrowsArgumentNull("value", () => new AggregateBucketAutoGranularity(null));
            new AggregateBucketAutoGranularity("R5").Value.Should().Be("R5");
            AggregateBucketAutoGranularity.PowersOf2.Value.Should().Be("POWERSOF2");
            AggregateBucketAutoGranularity.S1_2_5.Value.Should().Be("1-2-5");
            // default(struct) bypasses the constructor and reads null; it does not count against the non-null Value
            default(AggregateBucketAutoGranularity).Value.Should().BeNull();
        }

        [Fact]
        public void AggregateBucketAutoOptions_and_AggregateBucketOptions_should_use_Optional()
        {
            Property(typeof(AggregateBucketAutoOptions), "Granularity").ReadState.Should().Be(NullabilityState.NotNull, "Optional<T> is a struct");
            Property(typeof(AggregateBucketOptions<BsonValue>), "DefaultBucket").ReadState.Should().Be(NullabilityState.NotNull, "Optional<T> is a struct");
        }

        [Fact]
        public void AggregateBucketAutoOptions_and_AggregateBucketOptions_behavior_should_be_unchanged()
        {
            var autoOptions = new AggregateBucketAutoOptions();
            autoOptions.Granularity.HasValue.Should().BeFalse();
            Record.Exception(() => autoOptions.Granularity.Value).Should().BeOfType<InvalidOperationException>();
            autoOptions.Granularity = AggregateBucketAutoGranularity.R10;
            autoOptions.Granularity.Value.Value.Should().Be("R10");

            var options = new AggregateBucketOptions<BsonValue>();
            options.DefaultBucket.HasValue.Should().BeFalse("unset");
            options.DefaultBucket = (BsonValue)"other";
            options.DefaultBucket.Value.Should().Be((BsonValue)"other");
            options.DefaultBucket = (BsonValue)null;
            options.DefaultBucket.HasValue.Should().BeTrue("set to null is distinct from unset");
            options.DefaultBucket.Value.Should().BeNull();
        }

        [Fact]
        public void Aggregate_result_carriers_should_have_non_null_ids_where_not_generic()
        {
            var bucketAutoResult = typeof(AggregateBucketAutoResult<BsonValue>);
            Property(bucketAutoResult, "Id").ReadState.Should().Be(NullabilityState.NotNull);
            Param(Constructor(bucketAutoResult, typeof(AggregateBucketAutoResultId<BsonValue>), typeof(long)), 0).WriteState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void Aggregate_result_carriers_behavior_should_be_unchanged()
        {
            var bucket = new AggregateBucketResult<string>(null, 2);
            bucket.Id.Should().BeNull("the constructor stores a bare TValue as is");
            bucket.Count.Should().Be(2);

            var id = new AggregateBucketAutoResultId<string>("a", "z");
            id.Min.Should().Be("a");
            id.Max.Should().Be("z");
            new AggregateBucketAutoResultId<string>(null, null).Min.Should().BeNull();

            var auto = new AggregateBucketAutoResult<string>(id, 3);
            auto.Id.Should().BeSameAs(id);
            auto.Min.Should().Be("a");
            auto.Max.Should().Be("z");
            var fromBounds = new AggregateBucketAutoResult<string>("b", "c", 4);
            fromBounds.Id.Min.Should().Be("b");
            fromBounds.Max.Should().Be("c");
            fromBounds.Count.Should().Be(4);

            new AggregateCountResult(5).Count.Should().Be(5);
            var sortByCount = new AggregateSortByCountResult<string>(null, 6);
            sortByCount.Id.Should().BeNull("the constructor stores a bare TId as is");
            sortByCount.Count.Should().Be(6);
        }

        [Fact]
        public void AggregateBucketAutoResultIdSerializer_should_map_BSON_null_and_follow_the_serializer_conventions()
        {
            var type = typeof(AggregateBucketAutoResultIdSerializer<int>);
            type.BaseType.Should().Be(typeof(ClassSerializerBase<AggregateBucketAutoResultId<int>>));
            // ClassSerializerBase<TValue> maps BSON null to C# null, so TValue is declared nullable (MongoDBRefSerializer/GeoJSON precedent)
            BaseTypeFlag(type, 1).Should().Be(2, "the serializer should derive from ClassSerializerBase<AggregateBucketAutoResultId<TValue>?>");
            Param(Constructor(type, typeof(IBsonSerializer<int>)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(Method(type, "Equals", typeof(object)), 0).WriteState.Should().Be(NullabilityState.Nullable);

            var tryGet = Method(type, "TryGetMemberSerializationInfo", typeof(string), typeof(BsonSerializationInfo).MakeByRefType());
            Param(tryGet, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(tryGet, 1).ReadState.Should().Be(NullabilityState.Nullable);
            tryGet.GetParameters()[1].GetCustomAttribute<NotNullWhenAttribute>().ReturnValue.Should().BeTrue();

            var create = typeof(AggregateBucketAutoResultIdSerializer).GetMethod("Create");
            Param(create, 0).WriteState.Should().Be(NullabilityState.NotNull);
            var createReturn = Return(create);
            createReturn.ReadState.Should().Be(NullabilityState.NotNull);
            createReturn.GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.Nullable, "Create returns the serializer as IBsonSerializer<AggregateBucketAutoResultId<TValue>?>");
        }

        [Fact]
        public void AggregateBucketAutoResultIdSerializer_behavior_should_be_unchanged()
        {
            AssertThrowsArgumentNull("valueSerializer", () => new AggregateBucketAutoResultIdSerializer<int>(null));
            AssertThrowsArgumentNull("valueSerializer", () => AggregateBucketAutoResultIdSerializer.Create<int>(null));

            var serializer = AggregateBucketAutoResultIdSerializer.Create(Int32Serializer.Instance);
            serializer.Should().BeOfType<AggregateBucketAutoResultIdSerializer<int>>();
            var document = new BsonDocument { { "min", 1 }, { "max", 5 } };
            using (var documentReader = new BsonDocumentReader(document))
            {
                var deserialized = serializer.Deserialize(BsonDeserializationContext.CreateRoot(documentReader));
                deserialized.Min.Should().Be(1);
                deserialized.Max.Should().Be(5);
                deserialized.ToBsonDocument(serializer).Should().Be(document);
            }

            // a missing bound stays default (null for a reference-type TValue)
            var stringSerializer = new AggregateBucketAutoResultIdSerializer<string>(new StringSerializer());
            using (var documentReader = new BsonDocumentReader(new BsonDocument("max", "z")))
            {
                var deserialized = stringSerializer.Deserialize(BsonDeserializationContext.CreateRoot(documentReader));
                deserialized.Min.Should().BeNull();
                deserialized.Max.Should().Be("z");
            }

            // BSON null maps to a null instance (ClassSerializerBase)
            using (var reader = new BsonDocumentReader(new BsonDocument("v", BsonNull.Value)))
            {
                reader.ReadStartDocument();
                reader.ReadName("v");
                stringSerializer.Deserialize(BsonDeserializationContext.CreateRoot(reader)).Should().BeNull();
            }

            var typed = (AggregateBucketAutoResultIdSerializer<int>)serializer;
            typed.TryGetMemberSerializationInfo("Min", out var info).Should().BeTrue();
            info.ElementName.Should().Be("min");
            typed.TryGetMemberSerializationInfo("Other", out info).Should().BeFalse();
            info.Should().BeNull();
            typed.TryGetMemberSerializationInfo(null, out info).Should().BeFalse("unchanged: a null name falls to the default arm");
            typed.Equals(null).Should().BeFalse();
            typed.Equals(new AggregateBucketAutoResultIdSerializer<int>(Int32Serializer.Instance)).Should().BeTrue();
        }

        [Fact]
        public void AggregateFacet_should_have_guarded_name_and_pipeline_and_a_nullable_output_serializer()
        {
            var create = typeof(AggregateFacet).GetMethod("Create");
            Param(create, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(create, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Return(create).ReadState.Should().Be(NullabilityState.NotNull);

            var baseType = typeof(AggregateFacet<BsonDocument>);
            Param(Constructor(baseType, typeof(string)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Property(baseType, "Name").ReadState.Should().Be(NullabilityState.NotNull);
            // PipelineDefinition.OutputSerializer is null for a pipeline built without an output serializer; the $facet stage substitutes the registry's
            Property(baseType, "OutputSerializer").ReadState.Should().Be(NullabilityState.Nullable);
            Property(baseType, "OutputType").ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(baseType, "RenderPipeline", typeof(RenderArgs<BsonDocument>))).ReadState.Should().Be(NullabilityState.NotNull);

            var type = typeof(AggregateFacet<BsonDocument, BsonDocument>);
            var ctor = Constructor(type, typeof(string), typeof(PipelineDefinition<BsonDocument, BsonDocument>));
            Param(ctor, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Property(type, "Pipeline").ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, "OutputSerializer").ReadState.Should().Be(NullabilityState.Nullable);
        }

        [Fact]
        public void AggregateFacet_behavior_should_be_unchanged()
        {
            var pipeline = new BsonDocumentStagePipelineDefinition<BsonDocument, BsonDocument>(new[] { new BsonDocument("$match", new BsonDocument("x", 1)) });
            AssertThrowsArgumentNull("name", () => AggregateFacet.Create<BsonDocument, BsonDocument>(null, pipeline));
            AssertThrowsArgumentNull("pipeline", () => AggregateFacet.Create<BsonDocument, BsonDocument>("f", null));

            var facet = AggregateFacet.Create("f", pipeline);
            facet.Name.Should().Be("f");
            facet.Pipeline.Should().BeSameAs(pipeline);
            facet.OutputSerializer.Should().BeNull("the pipeline was built without an output serializer");
            facet.OutputType.Should().Be(typeof(BsonDocument));
            var args = new RenderArgs<BsonDocument>(BsonDocumentSerializer.Instance, BsonSerializer.SerializerRegistry);
            facet.RenderPipeline(args).Should().Be(new BsonArray { new BsonDocument("$match", new BsonDocument("x", 1)) });

            var withSerializer = AggregateFacet.Create("g", new BsonDocumentStagePipelineDefinition<BsonDocument, BsonDocument>(new BsonDocument[0], BsonDocumentSerializer.Instance));
            withSerializer.OutputSerializer.Should().BeSameAs(BsonDocumentSerializer.Instance);
        }

        [Fact]
        public void AggregateFacetResult_should_have_non_null_name_and_output()
        {
            var baseType = typeof(AggregateFacetResult);
            Param(Constructor(baseType, typeof(string)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Property(baseType, "Name").ReadState.Should().Be(NullabilityState.NotNull);
            Return(baseType.GetMethod("Output")).ReadState.Should().Be(NullabilityState.NotNull);

            var type = typeof(AggregateFacetResult<BsonDocument>);
            var ctor = Constructor(type, typeof(string), typeof(IEnumerable<BsonDocument>));
            Param(ctor, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).WriteState.Should().Be(NullabilityState.NotNull);
            // the constructor guards output; the public setter is unguarded but every in-repo creator goes through the constructor
            AssertReadWrite(type, "Output", NullabilityState.NotNull);
        }

        [Fact]
        public void AggregateFacetResult_behavior_should_be_unchanged()
        {
            AssertThrowsArgumentNull("name", () => new AggregateFacetResult<int>(null, new[] { 1 }));
            AssertThrowsArgumentNull("output", () => new AggregateFacetResult<int>("f", null));

            var list = new List<int> { 1, 2 };
            AggregateFacetResult result = new AggregateFacetResult<int>("f", list);
            result.Name.Should().Be("f");
            result.Output<int>().Should().BeSameAs(list, "an IReadOnlyList<T> is stored as is");
            new AggregateFacetResult<int>("g", list.Where(x => x > 1)).Output.Should().Equal(2);
            // Output<T>() with the wrong T is a cast to AggregateFacetResult<T>
            Record.Exception(() => result.Output<string>()).Should().BeOfType<InvalidCastException>();
            // the public setter does not guard: a null is stored as before
            var typed = new AggregateFacetResult<int>("h", list);
            typed.Output = null;
            typed.Output.Should().BeNull();
        }

        [Fact]
        public void AggregateFacetResults_and_serializer_should_be_non_null()
        {
            var type = typeof(AggregateFacetResults);
            Param(Constructor(type, typeof(AggregateFacetResult[])), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Property(type, "Facets").ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, "Facets").GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull);

            var serializerType = typeof(AggregateFacetResultsSerializer);
            // Deserialize reads a document unconditionally (no BSON null mapping), so the type argument stays non-null
            BaseTypeFlag(serializerType, 1).Should().Be(1, "the serializer should derive from SerializerBase<AggregateFacetResults>");
            var ctor = Constructor(serializerType, typeof(IEnumerable<string>), typeof(IEnumerable<IBsonSerializer>));
            Param(ctor, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Return(Method(serializerType, "Deserialize", typeof(BsonDeserializationContext), typeof(BsonDeserializationArgs))).ReadState.Should().Be(NullabilityState.NotNull);
            Param(Method(serializerType, "Equals", typeof(object)), 0).WriteState.Should().Be(NullabilityState.Nullable);
        }

        [Fact]
        public void AggregateFacetResults_behavior_should_be_unchanged()
        {
            AssertThrowsArgumentNull("facets", () => new AggregateFacetResults(null));

            var serializer = new AggregateFacetResultsSerializer(new[] { "a", "b" }, new IBsonSerializer[] { BsonDocumentSerializer.Instance, Int32Serializer.Instance });
            var document = BsonDocument.Parse("{ a : [{ x : 1 }], b : [1, 2] }");
            using (var documentReader = new BsonDocumentReader(document))
            {
                var results = serializer.Deserialize(BsonDeserializationContext.CreateRoot(documentReader));
                results.Facets.Select(f => f.Name).Should().Equal("a", "b");
                results.Facets[0].Output<BsonDocument>().Should().Equal(new BsonDocument("x", 1));
                results.Facets[1].Output<int>().Should().Equal(1, 2);
            }

            using (var documentReader = new BsonDocumentReader(BsonDocument.Parse("{ a : [] }")))
            {
                Record.Exception(() => serializer.Deserialize(BsonDeserializationContext.CreateRoot(documentReader))).Should().BeOfType<BsonSerializationException>("a missing facet throws");
            }

            using (var documentReader = new BsonDocumentReader(BsonDocument.Parse("{ a : [], b : [], c : [] }")))
            {
                Record.Exception(() => serializer.Deserialize(BsonDeserializationContext.CreateRoot(documentReader))).Should().BeOfType<BsonSerializationException>("an unexpected facet throws");
            }

            // a BSON null facet deserializes to a null array, which the AggregateFacetResult<TOutput> constructor rejects (through reflection)
            using (var documentReader = new BsonDocumentReader(BsonDocument.Parse("{ a : null, b : [] }")))
            {
                var exception = Record.Exception(() => serializer.Deserialize(BsonDeserializationContext.CreateRoot(documentReader)));
                exception.Should().BeOfType<TargetInvocationException>();
                exception.InnerException.Should().BeOfType<ArgumentNullException>().Which.ParamName.Should().Be("output");
            }

            serializer.Equals(null).Should().BeFalse();
            serializer.Equals(new AggregateFacetResultsSerializer(new[] { "a", "b" }, new IBsonSerializer[] { BsonDocumentSerializer.Instance, Int32Serializer.Instance })).Should().BeTrue();
        }

        // ---- Expression, window and densify types ----

        [Fact]
        public void Mql_option_types_should_have_a_nullable_format_and_nullable_was_set_values()
        {
            AssertReadWrite(typeof(ConvertOptions), "Format", NullabilityState.Nullable);
            var byRefObject = typeof(object).MakeByRefType();
            foreach (var (type, name) in new[]
            {
                (typeof(ConvertOptions), "OnErrorWasSet"),
                (typeof(ConvertOptions), "OnNullWasSet"),
                (typeof(ConvertOptions<string>), "OnErrorWasSet"),
                (typeof(ConvertOptions<string>), "OnNullWasSet"),
                (typeof(DeserializeEJsonOptions), "OnErrorWasSet"),
                (typeof(DeserializeEJsonOptions<string>), "OnErrorWasSet"),
                (typeof(SerializeEJsonOptions), "OnErrorWasSet"),
                (typeof(SerializeEJsonOptions<string>), "OnErrorWasSet")
            })
            {
                // the out value is default(TTo) while unset, and a value explicitly set to null is meaningful ("onNull : null")
                Param(Method(type, name, byRefObject), 0).ReadState.Should().Be(NullabilityState.Nullable, $"{type.Name}.{name}");
            }

            // TTo/TOutput carry their own nullability; [MaybeNull] says the getter returns default while unset (Setting<T>.Value precedent).
            // (Bare type-parameter write state is not asserted: reflection reports it as Unknown on some TFMs.)
            foreach (var (type, name) in new[]
            {
                (typeof(ConvertOptions<string>), "OnError"),
                (typeof(ConvertOptions<string>), "OnNull"),
                (typeof(DeserializeEJsonOptions<string>), "OnError"),
                (typeof(SerializeEJsonOptions<string>), "OnError")
            })
            {
                Property(type, name).ReadState.Should().Be(NullabilityState.Nullable, $"{type.Name}.{name}");
                type.GetProperty(name).GetMethod.ReturnParameter.GetCustomAttribute<MaybeNullAttribute>().Should().NotBeNull($"{type.Name}.{name}");
            }

            Return(Method(typeof(HashAlgorithmExtensions), "ToAlgorithmName", typeof(MqlHashAlgorithm))).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void Mql_option_types_behavior_should_be_unchanged()
        {
            var convert = new ConvertOptions<string>();
            convert.Format.Should().BeNull();
            convert.Format = "%Y";
            convert.Format.Should().Be("%Y");
            convert.Format = null;
            convert.Format.Should().BeNull();

            convert.OnErrorWasSet(out var onError).Should().BeFalse();
            onError.Should().BeNull("an unset reference-type onError reads default");
            convert.OnNullWasSet(out var onNull).Should().BeFalse();
            onNull.Should().BeNull();
            convert.OnError.Should().BeNull("the getter returns default(TTo) while unset");
            convert.OnNull = null;
            convert.OnNullWasSet(out onNull).Should().BeTrue("an explicit null is a set value");
            onNull.Should().BeNull();
            convert.OnError = "x";
            convert.OnErrorWasSet(out onError).Should().BeTrue();
            onError.Should().Be("x");

            var convertInt = new ConvertOptions<int>();
            convertInt.OnErrorWasSet(out onError).Should().BeFalse();
            onError.Should().Be(0);

            var deserialize = new DeserializeEJsonOptions<string>();
            deserialize.OnErrorWasSet(out onError).Should().BeFalse();
            onError.Should().BeNull();
            deserialize.OnError = null;
            deserialize.OnErrorWasSet(out onError).Should().BeTrue();
            onError.Should().BeNull();

            var serialize = new SerializeEJsonOptions<string>();
            serialize.Relaxed.Should().NotHaveValue();
            serialize.OnErrorWasSet(out onError).Should().BeFalse();
            onError.Should().BeNull();
            serialize.OnError = "e";
            serialize.OnErrorWasSet(out onError).Should().BeTrue();
            onError.Should().Be("e");

            MqlHashAlgorithm.SHA256.ToAlgorithmName().Should().Be("sha256");
            MqlHashAlgorithm.XXH64.ToAlgorithmName().Should().Be("xxh64");
            Record.Exception(() => MqlHashAlgorithm.Undefined.ToAlgorithmName()).Should().BeOfType<ArgumentOutOfRangeException>();
        }

        [Fact]
        public void StringOrRegularExpression_should_allow_null_values_except_from_Regex()
        {
            var type = typeof(StringOrRegularExpression);
            // a null string or regular expression is stored and rendered as BSON null by $in/$nin
            Param(Constructor(type, typeof(string)), 0).WriteState.Should().Be(NullabilityState.Nullable);
            Param(Constructor(type, typeof(BsonRegularExpression)), 0).WriteState.Should().Be(NullabilityState.Nullable);
            Property(type, "String").ReadState.Should().Be(NullabilityState.Nullable);
            Property(type, "RegularExpression").ReadState.Should().Be(NullabilityState.Nullable);
            Property(type, "Type").ReadState.Should().Be(NullabilityState.NotNull);

            var fromString = Method(type, "op_Implicit", typeof(string));
            Param(fromString, 0).WriteState.Should().Be(NullabilityState.Nullable);
            Return(fromString).ReadState.Should().Be(NullabilityState.NotNull);
            var fromRegularExpression = Method(type, "op_Implicit", typeof(BsonRegularExpression));
            Param(fromRegularExpression, 0).WriteState.Should().Be(NullabilityState.Nullable);
            Return(fromRegularExpression).ReadState.Should().Be(NullabilityState.NotNull);
            // new BsonRegularExpression(Regex) guards
            var fromRegex = Method(type, "op_Implicit", typeof(System.Text.RegularExpressions.Regex));
            Param(fromRegex, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Return(fromRegex).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void StringOrRegularExpression_behavior_should_be_unchanged()
        {
            StringOrRegularExpression fromString = "a";
            fromString.Type.Should().Be(typeof(string));
            fromString.String.Should().Be("a");
            // the doc comment says "returns null if value is not a BsonRegularExpression", but the cast throws
            Record.Exception(() => fromString.RegularExpression).Should().BeOfType<InvalidCastException>();

            StringOrRegularExpression fromNullString = (string)null;
            fromNullString.Should().NotBeNull();
            fromNullString.Type.Should().Be(typeof(string));
            fromNullString.String.Should().BeNull();
            fromNullString.RegularExpression.Should().BeNull("a null value casts to any reference type");

            var regularExpression = new BsonRegularExpression("^a", "i");
            StringOrRegularExpression fromRegularExpression = regularExpression;
            fromRegularExpression.Type.Should().Be(typeof(BsonRegularExpression));
            fromRegularExpression.RegularExpression.Should().BeSameAs(regularExpression);
            Record.Exception(() => fromRegularExpression.String).Should().BeOfType<InvalidCastException>();

            var fromNullRegularExpression = new StringOrRegularExpression((BsonRegularExpression)null);
            fromNullRegularExpression.Type.Should().Be(typeof(BsonRegularExpression));
            fromNullRegularExpression.RegularExpression.Should().BeNull();

            StringOrRegularExpression fromRegex = new System.Text.RegularExpressions.Regex("^b");
            fromRegex.RegularExpression.Pattern.Should().Be("^b");
            AssertThrowsArgumentNull("regex", () => { StringOrRegularExpression _ = (System.Text.RegularExpressions.Regex)null; });

            // the LINQ translator renders a null string as BSON null; the builder's BsonStringSerializer rejects it (unchanged)
            var renderArgs = new RenderArgs<BsonDocument>(BsonDocumentSerializer.Instance, BsonSerializer.SerializerRegistry);
            var values = new[] { new StringOrRegularExpression((string)null), "b", regularExpression };
            var linqFilter = Builders<BsonDocument>.Filter.Where(d => d["f"].AsString.StringIn(values));
            linqFilter.Render(renderArgs).Should().Be(new BsonDocument("f", new BsonDocument("$in", new BsonArray { BsonNull.Value, "b", regularExpression })));
            var builderFilter = Builders<BsonDocument>.Filter.StringIn("f", values);
            Record.Exception(() => builderFilter.Render(renderArgs)).Should().BeOfType<ArgumentNullException>().Which.ParamName.Should().Be("value");
            Builders<BsonDocument>.Filter.StringIn("f", values.Skip(1)).Render(renderArgs).Should().Be(new BsonDocument("f", new BsonDocument("$in", new BsonArray { "b", regularExpression })));
        }

        [Fact]
        public void ClientSideProjectionDeserializer_should_have_guarded_constructor_parameters()
        {
            var type = typeof(ClientSideProjectionDeserializer<BsonDocument, int>);
            var ctor = Constructor(type, typeof(IBsonSerializer<BsonDocument>), typeof(Func<BsonDocument, int>));
            Param(ctor, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).WriteState.Should().Be(NullabilityState.NotNull);

            var create = Method(typeof(ClientSideProjectionDeserializer), "Create", typeof(IBsonSerializer), typeof(System.Linq.Expressions.LambdaExpression));
            Param(create, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(create, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Return(create).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void ClientSideProjectionDeserializer_behavior_should_be_unchanged()
        {
            AssertThrowsArgumentNull("inputSerializer", () => new ClientSideProjectionDeserializer<BsonDocument, int>(null, d => 1));
            AssertThrowsArgumentNull("projector", () => new ClientSideProjectionDeserializer<BsonDocument, int>(BsonDocumentSerializer.Instance, null));

            System.Linq.Expressions.Expression<Func<BsonDocument, int>> projector = d => d["x"].AsInt32 + 1;
            var serializer = ClientSideProjectionDeserializer.Create(BsonDocumentSerializer.Instance, projector);
            var typed = serializer.Should().BeOfType<ClientSideProjectionDeserializer<BsonDocument, int>>().Subject;
            using (var reader = new BsonDocumentReader(new BsonDocument("x", 41)))
            {
                typed.Deserialize(BsonDeserializationContext.CreateRoot(reader)).Should().Be(42);
            }
        }

        [Fact]
        public void IExtensionManager_getters_should_be_non_null()
        {
            var type = typeof(IExtensionManager);
            Property(type, "SaslMechanisms").ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, "KmsProviders").ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, "AutoEncryptionProvider").ReadState.Should().Be(NullabilityState.NotNull);

            // the only implementer, ExtensionManager, creates all three in its constructor
            var extensions = MongoClientSettings.Extensions;
            extensions.SaslMechanisms.Should().NotBeNull();
            extensions.KmsProviders.Should().NotBeNull();
            extensions.AutoEncryptionProvider.Should().NotBeNull();
        }

        [Fact]
        public void DocumentsWindow_should_have_non_null_boundaries()
        {
            var type = typeof(DocumentsWindow);
            var keyword = typeof(KeywordDocumentsWindowBoundary);
            Property(type, "Current").ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, "Unbounded").ReadState.Should().Be(NullabilityState.NotNull);
            foreach (var parameterTypes in new[] { new[] { typeof(int), keyword }, new[] { keyword, typeof(int) }, new[] { keyword, keyword } })
            {
                var create = Method(type, "Create", parameterTypes);
                Return(create).ReadState.Should().Be(NullabilityState.NotNull);
                for (var i = 0; i < 2; i++)
                {
                    if (parameterTypes[i] == keyword)
                    {
                        Param(create, i).WriteState.Should().Be(NullabilityState.NotNull);
                    }
                }
            }
            Return(Method(type, "Create", typeof(int), typeof(int))).ReadState.Should().Be(NullabilityState.NotNull);
            var ctor = Constructor(type, typeof(DocumentsWindowBoundary), typeof(DocumentsWindowBoundary));
            Param(ctor, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Property(type, "LowerBoundary").ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, "UpperBoundary").ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(type, "ToString")).ReadState.Should().Be(NullabilityState.NotNull);

            Return(Method(typeof(DocumentsWindowBoundary), "Render")).ReadState.Should().Be(NullabilityState.NotNull);
            Param(Constructor(keyword, typeof(string)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Property(keyword, "Keyword").ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(keyword, "ToString")).ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(typeof(PositionDocumentsWindowBoundary), "ToString")).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void DocumentsWindow_behavior_should_be_unchanged()
        {
            DocumentsWindow.Create(-1, 1).ToString().Should().Be("documents : [-1, 1]");
            DocumentsWindow.Create(DocumentsWindow.Current, DocumentsWindow.Unbounded).ToString().Should().Be("documents : [\"current\", \"unbounded\"]");
            DocumentsWindow.Create(DocumentsWindow.Unbounded, 0).UpperBoundary.Should().BeOfType<PositionDocumentsWindowBoundary>().Which.Position.Should().Be(0);
            DocumentsWindow.Current.Keyword.Should().Be("current");
            DocumentsWindow.Current.Render().Should().Be(new BsonString("current"));
            new PositionDocumentsWindowBoundary(3).Render().Should().Be(new BsonInt32(3));

            AssertThrowsArgumentNull("lowerBoundary", () => DocumentsWindow.Create(null, DocumentsWindow.Current));
            AssertThrowsArgumentNull("upperBoundary", () => DocumentsWindow.Create(1, (KeywordDocumentsWindowBoundary)null));
            AssertThrowsArgumentNull("keyword", () => new KeywordDocumentsWindowBoundary(null));
            Record.Exception(() => new KeywordDocumentsWindowBoundary("")).Should().BeOfType<ArgumentException>();
        }

        [Fact]
        public void RangeWindow_should_have_non_null_boundaries_and_a_nullable_render_serializer()
        {
            var type = typeof(RangeWindow);
            var keyword = typeof(KeywordRangeWindowBoundary);
            var time = typeof(TimeRangeWindowBoundary);
            Property(type, "Current").ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, "Unbounded").ReadState.Should().Be(NullabilityState.NotNull);
            foreach (var create in type.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "Create"))
            {
                Return(create).ReadState.Should().Be(NullabilityState.NotNull);
                foreach (var parameter in create.GetParameters().Where(p => !p.ParameterType.IsGenericParameter))
                {
                    __context.Create(parameter).WriteState.Should().Be(NullabilityState.NotNull, $"Create({parameter.ParameterType.Name} {parameter.Name})");
                }
            }
            foreach (var name in new[] { "Days", "Hours", "Milliseconds", "Minutes", "Months", "Quarters", "Seconds", "Weeks", "Years" })
            {
                Return(Method(type, name, typeof(int))).ReadState.Should().Be(NullabilityState.NotNull);
            }
            var ctor = Constructor(type, typeof(RangeWindowBoundary), typeof(RangeWindowBoundary));
            Param(ctor, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Property(type, "LowerBoundary").ReadState.Should().Be(NullabilityState.NotNull);
            Property(type, "UpperBoundary").ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(type, "ToString")).ReadState.Should().Be(NullabilityState.NotNull);

            // the SetWindowFields translator passes a null value serializer for keyword and time boundaries
            foreach (var boundaryType in new[] { typeof(RangeWindowBoundary), keyword, time, typeof(ValueRangeWindowBoundary<int>) })
            {
                var render = Method(boundaryType, "Render", typeof(IBsonSerializer));
                Param(render, 0).WriteState.Should().Be(NullabilityState.Nullable, boundaryType.Name);
                Return(render).ReadState.Should().Be(NullabilityState.NotNull, boundaryType.Name);
            }
            Param(Constructor(keyword, typeof(string)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Property(keyword, "Keyword").ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(keyword, "ToString")).ReadState.Should().Be(NullabilityState.NotNull);
            Param(Constructor(time, typeof(int), typeof(string)), 1).WriteState.Should().Be(NullabilityState.NotNull);
            Property(time, "Unit").ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(time, "ToString")).ReadState.Should().Be(NullabilityState.NotNull);
            Property(typeof(ValueRangeWindowBoundary), "ValueType").ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(typeof(ValueRangeWindowBoundary<int>), "ToString")).ReadState.Should().Be(NullabilityState.NotNull);

            var factoryCreate = Method(typeof(ValueRangeWindowBoundaryConvertingValueSerializerFactory), "Create", typeof(ValueRangeWindowBoundary), typeof(IBsonSerializer));
            Param(factoryCreate, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(factoryCreate, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Return(factoryCreate).ReadState.Should().Be(NullabilityState.NotNull);
            var converting = typeof(ValueRangeWindowBoundaryConvertingValueSerializer<long, int>);
            Param(Constructor(converting, typeof(IBsonSerializer<int>)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(Method(converting, "Equals", typeof(object)), 0).WriteState.Should().Be(NullabilityState.Nullable);
        }

        [Fact]
        public void RangeWindow_behavior_should_be_unchanged()
        {
            RangeWindow.Create(1, 5).ToString().Should().Be("range : [1, 5]");
            RangeWindow.Create(RangeWindow.Current, 5).ToString().Should().Be("range : [\"current\", 5]");
            RangeWindow.Create(RangeWindow.Days(-1), RangeWindow.Days(1)).ToString().Should().Be("range : [-1 (day), 1 (day)], unit : \"day\"");
            RangeWindow.Create(RangeWindow.Unbounded, RangeWindow.Hours(2)).ToString().Should().Be("range : [\"unbounded\", 2 (hour)], unit : \"hour\"");
            Record.Exception(() => RangeWindow.Create(RangeWindow.Days(1), RangeWindow.Hours(1))).Should().BeOfType<ArgumentException>();
            AssertThrowsArgumentNull("lowerBoundary", () => RangeWindow.Create((KeywordRangeWindowBoundary)null, RangeWindow.Current));
            AssertThrowsArgumentNull("upperBoundary", () => RangeWindow.Create(RangeWindow.Days(1), (TimeRangeWindowBoundary)null));
            AssertThrowsArgumentNull("keyword", () => new KeywordRangeWindowBoundary(null));
            AssertThrowsArgumentNull("unit", () => new TimeRangeWindowBoundary(1, null));

            // a null reference-type value is stored; its ToString throws as before
            var nullValue = (ValueRangeWindowBoundary<string>)RangeWindow.Create<string>(null, RangeWindow.Unbounded).LowerBoundary;
            nullValue.Value.Should().BeNull();
            Record.Exception(() => nullValue.ToString()).Should().BeOfType<NullReferenceException>();

            // keyword and time boundaries ignore the value serializer; a value boundary rejects a null one
            RangeWindow.Current.Render(null).Should().Be(new BsonString("current"));
            RangeWindow.Days(3).Render(null).Should().Be(new BsonInt32(3));
            var valueBoundary = (ValueRangeWindowBoundary<int>)RangeWindow.Create(1, 2).LowerBoundary;
            valueBoundary.Render(Int32Serializer.Instance).Should().Be(new BsonInt32(1));
            Record.Exception(() => valueBoundary.Render(null)).Should().BeOfType<ArgumentNullException>();

            ValueRangeWindowBoundaryConvertingValueSerializerFactory.Create(valueBoundary, Int32Serializer.Instance).Should().BeSameAs(Int32Serializer.Instance);
            var converting = ValueRangeWindowBoundaryConvertingValueSerializerFactory.Create(valueBoundary, Int64Serializer.Instance);
            converting.Should().BeOfType<ValueRangeWindowBoundaryConvertingValueSerializer<int, long>>();
            valueBoundary.Render(converting).Should().Be(new BsonInt64(1));
            Record.Exception(() => ValueRangeWindowBoundaryConvertingValueSerializerFactory.Create(valueBoundary, StringSerializer.Instance)).Should().BeOfType<InvalidOperationException>();
        }

        [Fact]
        public void DensifyRange_types_should_be_non_null()
        {
            var type = typeof(DensifyRange);
            var bounds = typeof(DensifyBounds);
            var dateTime = Method(type, "DateTime", bounds, typeof(int), typeof(DensifyDateTimeUnit));
            Param(dateTime, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Return(dateTime).ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(type, "DateTime", typeof(DateTime), typeof(DateTime), typeof(int), typeof(DensifyDateTimeUnit))).ReadState.Should().Be(NullabilityState.NotNull);
            foreach (var numeric in type.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "Numeric"))
            {
                Return(numeric).ReadState.Should().Be(NullabilityState.NotNull);
                if (numeric.GetParameters()[0].ParameterType == bounds)
                {
                    Param(numeric, 0).WriteState.Should().Be(NullabilityState.NotNull);
                }
            }
            Return(Method(type, "Render")).ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(type, "ToString")).ReadState.Should().Be(NullabilityState.NotNull);

            Property(bounds, "Full").ReadState.Should().Be(NullabilityState.NotNull);
            Property(bounds, "Partition").ReadState.Should().Be(NullabilityState.NotNull);
            Property(bounds, "Keyword").ReadState.Should().Be(NullabilityState.NotNull);

            var numericRange = typeof(DensifyNumericRange<int>);
            Param(Constructor(numericRange, typeof(DensifyNumericBounds<int>), typeof(int)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Property(numericRange, "Bounds").ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(typeof(DensifyNumericBounds<int>), "Render")).ReadState.Should().Be(NullabilityState.NotNull);
            Property(typeof(DensifyKeywordNumericBounds<int>), "Keyword").ReadState.Should().Be(NullabilityState.NotNull);
            Param(Constructor(typeof(DensifyKeywordNumericBounds<int>), typeof(string)), 0).WriteState.Should().Be(NullabilityState.NotNull);

            var dateTimeRange = typeof(DensifyDateTimeRange);
            Param(Constructor(dateTimeRange, typeof(DensifyDateTimeBounds), typeof(int), typeof(DensifyDateTimeUnit)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Property(dateTimeRange, "Bounds").ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(typeof(DensifyDateTimeBounds), "Render")).ReadState.Should().Be(NullabilityState.NotNull);
            Property(typeof(DensifyKeywordDateTimeBounds), "Keyword").ReadState.Should().Be(NullabilityState.NotNull);
            Param(Constructor(typeof(DensifyKeywordDateTimeBounds), typeof(string)), 0).WriteState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void DensifyRange_behavior_should_be_unchanged()
        {
            DensifyRange.Numeric(1, 10, 2).Render().Should().Be(BsonDocument.Parse("{ step : 2, bounds : [1, 10] }"));
            DensifyRange.Numeric(DensifyBounds.Full, 1.5).Render().Should().Be(BsonDocument.Parse("{ step : 1.5, bounds : 'full' }"));
            DensifyRange.Numeric(1, 10, 2).ToString().Should().Be("{ \"step\" : 2, \"bounds\" : [1, 10] }");
            DensifyRange.DateTime(DensifyBounds.Partition, 1, DensifyDateTimeUnit.Days).Render().Should().Be(new BsonDocument { { "step", 1L }, { "unit", "day" }, { "bounds", "partition" } });
            DensifyBounds.Full.Keyword.Should().Be("full");

            // the bounds factories dereference their DensifyBounds without a guard
            Record.Exception(() => DensifyRange.DateTime(null, 1, DensifyDateTimeUnit.Days)).Should().BeOfType<NullReferenceException>();
            Record.Exception(() => DensifyRange.Numeric<int>(null, 1)).Should().BeOfType<NullReferenceException>();
            AssertThrowsArgumentNull("bounds", () => new DensifyNumericRange<int>(null, 1));
            AssertThrowsArgumentNull("bounds", () => new DensifyDateTimeRange(null, 1, DensifyDateTimeUnit.Days));
            AssertThrowsArgumentNull("keyword", () => new DensifyKeywordNumericBounds<int>(null));
            AssertThrowsArgumentNull("keyword", () => new DensifyKeywordDateTimeBounds(null));
            Record.Exception(() => DensifyRange.Numeric("a", "b", "c")).Should().BeOfType<ArgumentException>();
        }

        // ---- Search and vector search index models and options ----

        private static RenderArgs<BsonDocument> SearchRenderArgs() => new RenderArgs<BsonDocument>(BsonDocumentSerializer.Instance, BsonSerializer.SerializerRegistry);

        [Fact]
        public void CreateSearchIndexModel_should_have_a_nullable_name_and_a_non_null_definition()
        {
            var type = typeof(CreateSearchIndexModel);
            Property(type, "Name").ReadState.Should().Be(NullabilityState.Nullable);
            Property(type, "Definition").ReadState.Should().Be(NullabilityState.NotNull);

            var nameAndDefinition = Constructor(type, typeof(string), typeof(BsonDocument));
            Param(nameAndDefinition, 0).WriteState.Should().Be(NullabilityState.Nullable);
            Param(nameAndDefinition, 1).WriteState.Should().Be(NullabilityState.NotNull);
            var nameTypeAndDefinition = Constructor(type, typeof(string), typeof(SearchIndexType?), typeof(BsonDocument));
            Param(nameTypeAndDefinition, 0).WriteState.Should().Be(NullabilityState.Nullable);
            Param(nameTypeAndDefinition, 2).WriteState.Should().Be(NullabilityState.NotNull);
            Param(Constructor(type, typeof(string), typeof(SearchIndexType?)), 0).WriteState.Should().Be(NullabilityState.Nullable);

            foreach (var enumType in new[] { typeof(SearchIndexType), typeof(SearchScoreFunction), typeof(VectorSimilarity), typeof(VectorQuantization), typeof(VectorIndexingMethod), typeof(VectorEmbeddingModality), typeof(ScoreFusionNormalization), typeof(ScoreFusionCombinationMethod) })
            {
                enumType.IsEnum.Should().BeTrue(enumType.Name);
            }
        }

        [Fact]
        public void CreateSearchIndexModel_behavior_should_be_unchanged()
        {
            var definition = new BsonDocument("mappings", new BsonDocument("dynamic", true));

            // a null name is the server's default index name (CreateOne(definition, name: null) creates such a model)
            var model = new CreateSearchIndexModel(null, definition);
            model.Name.Should().BeNull();
            model.Type.Should().BeNull();
            model.Definition.Should().BeSameAs(definition);
            new CreateSearchIndexRequest(model.Name, model.Type, model.Definition).CreateIndexDocument().Should().Be(new BsonDocument("definition", definition));
            new CreateSearchIndexRequest("x", SearchIndexType.VectorSearch, definition).CreateIndexDocument().Should().Be(
                new BsonDocument { { "name", "x" }, { "type", "vectorSearch" }, { "definition", definition } });

            // the constructors do not guard the definition; a null one fails when read or when the request is built
            var withoutDefinition = new CreateSearchIndexModel("x", SearchIndexType.Search, null);
            Record.Exception(() => withoutDefinition.Definition).Should().BeOfType<NotSupportedException>();
            AssertThrowsArgumentNull("definition", () => new CreateSearchIndexRequest("x", null, null));

            // the vector subclasses use the protected constructor, which leaves the definition unset
            var vectorModel = new CreateVectorSearchIndexModel<BsonDocument>("v", "x", VectorSimilarity.Cosine, 2);
            vectorModel.Type.Should().Be(SearchIndexType.VectorSearch);
            Record.Exception(() => vectorModel.Definition).Should().BeOfType<NotSupportedException>();
        }

        [Fact]
        public void CreateVectorSearchIndexModelBase_should_have_a_non_null_field_and_filter_fields_and_nullable_stored_fields()
        {
            var type = typeof(CreateVectorSearchIndexModelBase<BsonDocument>);
            Property(type, "Field").ReadState.Should().Be(NullabilityState.NotNull);
            var filterFields = Property(type, "FilterFields");
            filterFields.ReadState.Should().Be(NullabilityState.NotNull);
            filterFields.GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull);
            foreach (var name in new[] { "IncludedStoredFields", "ExcludedStoredFields" })
            {
                var info = Property(type, name);
                info.ReadState.Should().Be(NullabilityState.Nullable, name);
                info.WriteState.Should().Be(NullabilityState.Nullable, name);
                info.GenericTypeArguments[0].ReadState.Should().Be(NullabilityState.NotNull, name);
            }

            var ctor = Constructor(type, typeof(FieldDefinition<BsonDocument>), typeof(string), typeof(FieldDefinition<BsonDocument>[]));
            Param(ctor, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 1).WriteState.Should().Be(NullabilityState.Nullable);
            Param(ctor, 2).WriteState.Should().Be(NullabilityState.Nullable);
            Param(ctor, 2).ElementType.WriteState.Should().Be(NullabilityState.NotNull);
            Return(Method(type, "Render", typeof(RenderArgs<BsonDocument>))).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void Vector_search_index_models_should_have_nullable_names_and_filter_and_field_arrays()
        {
            var fieldArray = typeof(FieldDefinition<BsonDocument>[]);
            var expression = typeof(Expression<Func<BsonDocument, object>>);
            var expressionArray = typeof(Expression<Func<BsonDocument, object>>[]);

            var vector = typeof(CreateVectorSearchIndexModel<BsonDocument>);
            var vectorCtor = Constructor(vector, typeof(FieldDefinition<BsonDocument>), typeof(string), typeof(VectorSimilarity), typeof(int), fieldArray);
            var vectorExpressionCtor = Constructor(vector, expression, typeof(string), typeof(VectorSimilarity), typeof(int), expressionArray);

            var auto = typeof(CreateAutoEmbeddingVectorSearchIndexModel<BsonDocument>);
            var autoCtor = Constructor(auto, typeof(FieldDefinition<BsonDocument>), typeof(string), typeof(string), fieldArray);
            var autoExpressionCtor = Constructor(auto, expression, typeof(string), typeof(string), expressionArray);
            Property(auto, "AutoEmbeddingModelName").ReadState.Should().Be(NullabilityState.NotNull);
            Param(autoCtor, 2).WriteState.Should().Be(NullabilityState.NotNull);
            Param(autoExpressionCtor, 2).WriteState.Should().Be(NullabilityState.NotNull);

            foreach (var (ctor, filterIndex) in new[] { (vectorCtor, 4), (vectorExpressionCtor, 4), (autoCtor, 3), (autoExpressionCtor, 3) })
            {
                var label = string.Join(", ", ctor.GetParameters().Select(p => p.ParameterType.Name));
                Param(ctor, 0).WriteState.Should().Be(NullabilityState.NotNull, label);
                Param(ctor, 1).WriteState.Should().Be(NullabilityState.Nullable, label);
                Param(ctor, filterIndex).WriteState.Should().Be(NullabilityState.Nullable, label);
                Param(ctor, filterIndex).ElementType.WriteState.Should().Be(NullabilityState.NotNull, label);
            }

            // a field selector's value is never evaluated, so its result may be null (x => x.NullableMember)
            foreach (var ctor in new[] { vectorExpressionCtor, autoExpressionCtor })
            {
                Param(ctor, 0).GenericTypeArguments[0].GenericTypeArguments[1].WriteState.Should().Be(NullabilityState.Nullable);
                Param(ctor, ctor.GetParameters().Length - 1).ElementType.GenericTypeArguments[0].GenericTypeArguments[1].WriteState.Should().Be(NullabilityState.Nullable);
            }

            foreach (var type in new[] { vector, auto })
            {
                foreach (var name in new[] { "WithIncludedStoredFields", "WithExcludedStoredFields" })
                {
                    var withFields = Method(type, name, fieldArray);
                    Param(withFields, 0).WriteState.Should().Be(NullabilityState.Nullable, $"{type.Name}.{name}");
                    Param(withFields, 0).ElementType.WriteState.Should().Be(NullabilityState.NotNull, $"{type.Name}.{name}");
                    Return(withFields).ReadState.Should().Be(NullabilityState.NotNull, $"{type.Name}.{name}");

                    var withExpressions = Method(type, name, expressionArray);
                    Param(withExpressions, 0).WriteState.Should().Be(NullabilityState.NotNull, $"{type.Name}.{name}");
                    Param(withExpressions, 0).ElementType.GenericTypeArguments[0].GenericTypeArguments[1].WriteState.Should().Be(NullabilityState.Nullable, $"{type.Name}.{name}");
                    Return(withExpressions).ReadState.Should().Be(NullabilityState.NotNull, $"{type.Name}.{name}");
                }
            }
        }

        [Fact]
        public void Vector_search_index_models_behavior_should_be_unchanged()
        {
            // the filter fields default to an empty list (a null params array too); the stored fields are null until a With* method sets them
            var model = new CreateVectorSearchIndexModel<BsonDocument>("v", null, VectorSimilarity.DotProduct, 2, (FieldDefinition<BsonDocument>[])null);
            model.Name.Should().BeNull();
            model.FilterFields.Should().BeEmpty();
            model.IncludedStoredFields.Should().BeNull();
            model.ExcludedStoredFields.Should().BeNull();
            model.Quantization.Should().BeNull();
            model.IndexingMethod.Should().BeNull();
            model.Render(SearchRenderArgs()).Should().Be(BsonDocument.Parse("{ fields : [{ type : 'vector', path : 'v', numDimensions : 2, similarity : 'dotProduct' }] }"));
            new CreateVectorSearchIndexModel<BsonDocument>(e => e["v"], "x", VectorSimilarity.Cosine, 2, (Expression<Func<BsonDocument, object>>[])null).FilterFields.Should().BeEmpty();

            var included = model.WithIncludedStoredFields("a");
            included.IncludedStoredFields.Should().HaveCount(1);
            included.ExcludedStoredFields.Should().BeNull();
            included.Render(SearchRenderArgs())["storedSource"].Should().Be(BsonDocument.Parse("{ include : ['a'] }"));
            var excluded = included.WithExcludedStoredFields("b");
            excluded.IncludedStoredFields.Should().BeNull();
            excluded.Render(SearchRenderArgs())["storedSource"].Should().Be(BsonDocument.Parse("{ exclude : ['b'] }"));
            var cleared = excluded.WithExcludedStoredFields((FieldDefinition<BsonDocument>[])null);
            cleared.ExcludedStoredFields.Should().BeNull();
            cleared.Render(SearchRenderArgs()).Contains("storedSource").Should().BeFalse();

            // guards: the field (directly or through ExpressionFieldDefinition) and the expression With* arrays (through Enumerable.Select)
            AssertThrowsArgumentNull("field", () => new CreateVectorSearchIndexModel<BsonDocument>((FieldDefinition<BsonDocument>)null, "x", VectorSimilarity.Cosine, 2));
            AssertThrowsArgumentNull("expression", () => new CreateVectorSearchIndexModel<BsonDocument>((Expression<Func<BsonDocument, object>>)null, "x", VectorSimilarity.Cosine, 2));
            AssertThrowsArgumentNull("field", () => new CreateAutoEmbeddingVectorSearchIndexModel<BsonDocument>((FieldDefinition<BsonDocument>)null, "x", "voyage-4"));
            AssertThrowsArgumentNull("source", () => model.WithIncludedStoredFields((Expression<Func<BsonDocument, object>>[])null));
            AssertThrowsArgumentNull("source", () => model.WithExcludedStoredFields((Expression<Func<BsonDocument, object>>[])null));

            // auto-embedding: an unset similarity and zero dimensions are omitted; the model name is rendered unconditionally
            var auto = new CreateAutoEmbeddingVectorSearchIndexModel<BsonDocument>("text", null, "voyage-4", "category");
            auto.Similarity.Should().BeNull();
            auto.Render(SearchRenderArgs()).Should().Be(BsonDocument.Parse(
                "{ fields : [{ type : 'autoEmbed', path : 'text', modality : 'text', model : 'voyage-4' }, { type : 'filter', path : 'category' }] }"));
            var withoutModelName = new CreateAutoEmbeddingVectorSearchIndexModel<BsonDocument>("text", "x", null);
            withoutModelName.AutoEmbeddingModelName.Should().BeNull("the constructor does not guard the model name");
            AssertThrowsArgumentNull("value", () => withoutModelName.Render(SearchRenderArgs()));
        }

        [Fact]
        public void QueryVector_should_have_non_null_inputs_and_results()
        {
            var type = typeof(QueryVector);
            Param(Constructor(type, typeof(string)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Param(Constructor(type, typeof(BsonBinaryData)), 0).WriteState.Should().Be(NullabilityState.NotNull);
            Property(type, "Vector").ReadState.Should().Be(NullabilityState.NotNull);

            var conversions = type.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "op_Implicit").ToList();
            conversions.Should().HaveCount(10);
            foreach (var conversion in conversions)
            {
                var input = conversion.GetParameters()[0].ParameterType;
                if (!input.IsValueType)
                {
                    Param(conversion, 0).WriteState.Should().Be(NullabilityState.NotNull, input.Name);
                }

                Return(conversion).ReadState.Should().Be(NullabilityState.NotNull, input.Name);
            }

            var toQueryVector = typeof(BinaryVectorDriverExtensions).GetMethod("ToQueryVector");
            Param(toQueryVector, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Return(toQueryVector).ReadState.Should().Be(NullabilityState.NotNull);

            var array = typeof(QueryVectorBsonArray<double>);
            Property(array, "Item").ReadState.Should().Be(NullabilityState.NotNull);
            Property(array, "Values").ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void QueryVector_behavior_should_be_unchanged()
        {
            QueryVector fromArray = new[] { 1.0, 2.0 };
            fromArray.Vector.Should().BeOfType<QueryVectorBsonArray<double>>().Which.Count.Should().Be(2);
            QueryVector fromText = "query";
            fromText.Vector.Should().Be(new BsonString("query"));
            QueryVector fromBinary = new BinaryVectorFloat32(new[] { 1.0f });
            fromBinary.Vector.Should().BeOfType<BsonBinaryData>().Which.SubType.Should().Be(BsonBinarySubType.Vector);

            // null inputs are rejected: guards for the string and binary data, an empty-array ArgumentException for a null array
            // (it converts to an empty ReadOnlyMemory), and the ToQueryVector default arm for a null binary vector
            AssertThrowsArgumentNull("text", () => new QueryVector((string)null));
            AssertThrowsArgumentNull("text", () => { QueryVector q = (string)null; });
            AssertThrowsArgumentNull("bsonBinaryData", () => new QueryVector((BsonBinaryData)null));
            foreach (var action in new Action[] { () => { QueryVector q = (double[])null; }, () => { QueryVector q = (float[])null; }, () => { QueryVector q = (int[])null; } })
            {
                var exception = Record.Exception(action);
                exception.Should().BeOfType<ArgumentException>().Which.ParamName.Should().Be("array");
            }

            Record.Exception(() => { QueryVector q = (BinaryVectorInt8)null; }).Should().BeOfType<InvalidOperationException>();
            Record.Exception(() => { QueryVector q = (BinaryVectorFloat32)null; }).Should().BeOfType<InvalidOperationException>();
            Record.Exception(() => { QueryVector q = (BinaryVectorPackedBit)null; }).Should().BeOfType<InvalidOperationException>();
            Record.Exception(() => BinaryVectorDriverExtensions.ToQueryVector<float>(null)).Should().BeOfType<InvalidOperationException>();

            var memoryArray = new QueryVectorBsonArray<int>(new[] { 3, 4 });
            memoryArray[1].Should().Be(new BsonDouble(4));
            memoryArray.Values.Should().Equal(new BsonDouble(3), new BsonDouble(4));
        }

        [Fact]
        public void VectorSearchOptions_and_fusion_options_should_have_nullable_optional_members()
        {
            foreach (var name in new[] { "Filter", "NestedFilter", "IndexName", "AutoEmbeddingModelName" })
            {
                AssertReadWrite(typeof(VectorSearchOptions<BsonDocument>), name, NullabilityState.Nullable);
            }

            AssertReadWrite(typeof(RankFusionOptions<BsonDocument>), "OutputSerializer", NullabilityState.Nullable);
            AssertReadWrite(typeof(ScoreFusionOptions<BsonDocument>), "OutputSerializer", NullabilityState.Nullable);
            AssertReadWrite(typeof(ScoreFusionOptions<BsonDocument>), "CombinationExpression", NullabilityState.Nullable);
        }

        [Fact]
        public void VectorSearchOptions_and_fusion_options_behavior_should_be_unchanged()
        {
            var options = new VectorSearchOptions<BsonDocument>();
            options.Filter.Should().BeNull();
            options.NestedFilter.Should().BeNull();
            options.IndexName.Should().BeNull();
            options.AutoEmbeddingModelName.Should().BeNull();
            options.EmbeddedScoreMode.Should().BeNull();
            options.NumberOfCandidates.Should().NotHaveValue();

            // unset options are omitted (the index defaults to "default")
            var stage = PipelineStageDefinitionBuilder.VectorSearch<BsonDocument>("v", new[] { 1.0 }, 1, options);
            var rendered = stage.Render(SearchRenderArgs()).Document["$vectorSearch"].AsBsonDocument;
            rendered["index"].Should().Be(new BsonString("default"));
            rendered.Contains("filter").Should().BeFalse();
            rendered.Contains("model").Should().BeFalse();
            rendered.Contains("nestedOptions").Should().BeFalse();

            var rankFusion = new RankFusionOptions<BsonDocument>();
            rankFusion.OutputSerializer.Should().BeNull();
            rankFusion.ScoreDetails.Should().BeFalse();
            var scoreFusion = new ScoreFusionOptions<BsonDocument>();
            scoreFusion.OutputSerializer.Should().BeNull();
            scoreFusion.CombinationMethod.Should().BeNull();
            scoreFusion.CombinationExpression.Should().BeNull();
        }

        [Fact]
        public void ScoreFusionScoreDetails_should_have_nullable_details_only()
        {
            var type = typeof(ScoreFusionScoreDetails);
            foreach (var name in new[] { "Description", "Normalization", "Combination" })
            {
                Property(type, name).ReadState.Should().Be(NullabilityState.NotNull, name);
            }

            Property(type, "Details").ReadState.Should().Be(NullabilityState.Nullable);
            Property(type, "Details").ElementType.ReadState.Should().Be(NullabilityState.NotNull);

            var ctor = Constructor(type, typeof(double), typeof(string), typeof(string), typeof(BsonDocument), typeof(BsonDocument[]));
            Param(ctor, 1).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 2).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 3).WriteState.Should().Be(NullabilityState.NotNull);
            Param(ctor, 4).WriteState.Should().Be(NullabilityState.Nullable);
        }

        [Fact]
        public void ScoreFusionScoreDetails_behavior_should_be_unchanged()
        {
            // a class map serializer that is not registered (freezing may register the object class map in the default registry: harmless and repeatable)
            var classMap = new BsonClassMap<ScoreFusionScoreDetails>(cm => cm.AutoMap());
            classMap.Freeze();
            var serializer = new BsonClassMapSerializer<ScoreFusionScoreDetails>(classMap);
            ScoreFusionScoreDetails Deserialize(string json)
            {
                using var reader = new BsonDocumentReader(BsonDocument.Parse(json));
                return serializer.Deserialize(BsonDeserializationContext.CreateRoot(reader));
            }

            var details = Deserialize("{ value : 1.5, description : 'd', normalization : 'none', combination : { method : 'avg' }, details : [{ inputPipelineName : 'a' }] }");
            details.Value.Should().Be(1.5);
            details.Description.Should().Be("d");
            details.Normalization.Should().Be("none");
            details.Combination.Should().Be(BsonDocument.Parse("{ method : 'avg' }"));
            details.Details.Should().HaveCount(1);

            // details has a default value of null; the other elements are required by the constructor
            Deserialize("{ value : 1.5, description : 'd', normalization : 'none', combination : { } }").Details.Should().BeNull();
            Record.Exception(() => Deserialize("{ value : 1.5, normalization : 'none', combination : { } }")).Should().BeOfType<BsonSerializationException>();
            Record.Exception(() => Deserialize("{ value : 1.5, description : 'd', combination : { } }")).Should().BeOfType<BsonSerializationException>();
            Record.Exception(() => Deserialize("{ value : 1.5, description : 'd', normalization : 'none' }")).Should().BeOfType<BsonSerializationException>();

            // a BSON null is stored as before (the server always sends a string or a document)
            var nulls = Deserialize("{ value : 1.5, description : null, normalization : null, combination : null }");
            nulls.Description.Should().BeNull();
            nulls.Normalization.Should().BeNull();
            nulls.Combination.Should().BeNull();
        }

        [Fact]
        public void RerankQuery_should_have_a_non_null_text()
        {
            var text = Method(typeof(RerankQuery), "Text", typeof(string));
            Param(text, 0).WriteState.Should().Be(NullabilityState.NotNull);
            Return(text).ReadState.Should().Be(NullabilityState.NotNull);
            Return(Method(typeof(RerankQuery), "Render")).ReadState.Should().Be(NullabilityState.NotNull);
        }

        [Fact]
        public void RerankQuery_behavior_should_be_unchanged()
        {
            RerankQuery.Text("q").Render().Should().Be(new BsonDocument("text", "q"));
            AssertThrowsArgumentNull("text", () => RerankQuery.Text(null));
            Record.Exception(() => RerankQuery.Text("")).Should().BeOfType<ArgumentException>();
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
    }
}
#endif
