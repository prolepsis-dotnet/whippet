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
using System.Net;
using System.Reflection;
using FluentAssertions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver.Core.Clusters;
using MongoDB.Driver.Core.Connections;
using MongoDB.Driver.Core.Operations;
using MongoDB.Driver.Core.Servers;
using Xunit;

namespace MongoDB.Driver.Tests
{
    // Contract tests for the nullable rollout of the MongoDB.Driver root options, write models, results, errors and
    // exceptions (Pass 1j): annotations that encode a deliberate decision must be visible to consumers through
    // reflection. These tests never connect to a server and do not change global state.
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
                if (states[i] != NullabilityState.Unknown) // Unknown marks a bare TDocument parameter (TFM-variable, not asserted)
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

            var throwIfNotAcknowledged = type.GetMethod("ThrowIfNotAcknowledged", BindingFlags.NonPublic | BindingFlags.Instance);
            Param(throwIfNotAcknowledged, 1).WriteState.Should().Be(NullabilityState.Nullable);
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
    }
}
#endif
