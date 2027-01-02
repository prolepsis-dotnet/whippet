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
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Whippet.Core.Misc;
using MongoDB.Whippet.Search;

namespace MongoDB.Whippet
{
    internal abstract class MongoCollectionBase<TDocument> : IMongoCollection<TDocument>
    {
        public abstract CollectionNamespace CollectionNamespace { get; }

        public abstract IMongoDatabase Database { get; }

        public abstract IBsonSerializer<TDocument> DocumentSerializer { get; }

        public abstract IMongoIndexManager<TDocument> Indexes { get; }

        public abstract IMongoSearchIndexManager SearchIndexes { get; }

        public abstract MongoCollectionSettings Settings { get; }

        public virtual IAsyncCursor<TResult> Aggregate<TResult>(IReadOnlyList<BsonDocument> pipeline, IBsonSerializer<TResult> resultSerializer, AggregateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual IAsyncCursor<TResult> Aggregate<TResult>(IClientSessionHandle session, IReadOnlyList<BsonDocument> pipeline, IBsonSerializer<TResult> resultSerializer, AggregateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public abstract Task<IAsyncCursor<TResult>> AggregateAsync<TResult>(IReadOnlyList<BsonDocument> pipeline, IBsonSerializer<TResult> resultSerializer, AggregateOptions options = null, CancellationToken cancellationToken = default(CancellationToken));

        public virtual Task<IAsyncCursor<TResult>> AggregateAsync<TResult>(IClientSessionHandle session, IReadOnlyList<BsonDocument> pipeline, IBsonSerializer<TResult> resultSerializer, AggregateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual void AggregateToCollection(IReadOnlyList<BsonDocument> pipeline, AggregateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual void AggregateToCollection(IClientSessionHandle session, IReadOnlyList<BsonDocument> pipeline, AggregateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual Task AggregateToCollectionAsync(IReadOnlyList<BsonDocument> pipeline, AggregateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual Task AggregateToCollectionAsync(IClientSessionHandle session, IReadOnlyList<BsonDocument> pipeline, AggregateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual BulkWriteResult<TDocument> BulkWrite(IEnumerable<WriteModel<TDocument>> requests, BulkWriteOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual BulkWriteResult<TDocument> BulkWrite(IClientSessionHandle session, IEnumerable<WriteModel<TDocument>> requests, BulkWriteOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public abstract Task<BulkWriteResult<TDocument>> BulkWriteAsync(IEnumerable<WriteModel<TDocument>> requests, BulkWriteOptions options = null, CancellationToken cancellationToken = default(CancellationToken));

        public virtual Task<BulkWriteResult<TDocument>> BulkWriteAsync(IClientSessionHandle session, IEnumerable<WriteModel<TDocument>> requests, BulkWriteOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual long CountDocuments(BsonDocument filter, CountOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual long CountDocuments(IClientSessionHandle session, BsonDocument filter, CountOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual Task<long> CountDocumentsAsync(BsonDocument filter, CountOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual Task<long> CountDocumentsAsync(IClientSessionHandle session, BsonDocument filter, CountOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual DeleteResult DeleteMany(BsonDocument filter, CancellationToken cancellationToken = default(CancellationToken))
        {
            return DeleteMany(filter, null, cancellationToken);
        }

        public virtual DeleteResult DeleteMany(BsonDocument filter, DeleteOptions options, CancellationToken cancellationToken = default(CancellationToken))
        {
            return DeleteMany(filter, options, (requests, bulkWriteOptions) => BulkWrite(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual DeleteResult DeleteMany(IClientSessionHandle session, BsonDocument filter, DeleteOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return DeleteMany(filter, options, (requests, bulkWriteOptions) => BulkWrite(session, requests, bulkWriteOptions, cancellationToken));
        }

        private DeleteResult DeleteMany(BsonDocument filter, DeleteOptions options, Func<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions, BulkWriteResult> bulkWriteFunc)
        {
            Ensure.IsNotNull(filter, nameof(filter));
            options = options ?? new DeleteOptions();

            var model = new DeleteManyModel<TDocument>(filter)
            {
                Collation = options.Collation,
                Hint = options.Hint
            };
            try
            {
                var bulkWriteOptions = new BulkWriteOptions
                {
                    Comment = options.Comment,
                    Let = options.Let,
                    Timeout = options.Timeout
                };
                var result = bulkWriteFunc(new[] { model }, bulkWriteOptions);
                return DeleteResult.FromCore(result);
            }
            catch (MongoBulkWriteException<TDocument> ex)
            {
                throw MongoWriteException.FromBulkWriteException(ex);
            }
        }

        public virtual Task<DeleteResult> DeleteManyAsync(BsonDocument filter, CancellationToken cancellationToken = default(CancellationToken))
        {
            return DeleteManyAsync(filter, null, cancellationToken);
        }

        public virtual Task<DeleteResult> DeleteManyAsync(BsonDocument filter, DeleteOptions options, CancellationToken cancellationToken = default(CancellationToken))
        {
            return DeleteManyAsync(filter, options, (requests, bulkWriteOptions) => BulkWriteAsync(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual Task<DeleteResult> DeleteManyAsync(IClientSessionHandle session, BsonDocument filter, DeleteOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return DeleteManyAsync(filter, options, (requests, bulkWriteOptions) => BulkWriteAsync(session, requests, bulkWriteOptions, cancellationToken));
        }

        private async Task<DeleteResult> DeleteManyAsync(BsonDocument filter, DeleteOptions options, Func<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions, Task<BulkWriteResult<TDocument>>> bulkWriteFuncAsync)
        {
            Ensure.IsNotNull(filter, nameof(filter));
            options = options ?? new DeleteOptions();

            var model = new DeleteManyModel<TDocument>(filter)
            {
                Collation = options.Collation,
                Hint = options.Hint
            };
            try
            {
                var bulkWriteOptions = new BulkWriteOptions
                {
                    Comment = options.Comment,
                    Let = options.Let,
                    Timeout = options.Timeout
                };
                var result = await bulkWriteFuncAsync(new[] { model }, bulkWriteOptions).ConfigureAwait(false);
                return DeleteResult.FromCore(result);
            }
            catch (MongoBulkWriteException<TDocument> ex)
            {
                throw MongoWriteException.FromBulkWriteException(ex);
            }
        }

        public virtual DeleteResult DeleteOne(BsonDocument filter, CancellationToken cancellationToken = default(CancellationToken))
        {
            return DeleteOne(filter, null, cancellationToken);
        }

        public virtual DeleteResult DeleteOne(BsonDocument filter, DeleteOptions options, CancellationToken cancellationToken = default(CancellationToken))
        {
            return DeleteOne(filter, options, (requests, bulkWriteOptions) => BulkWrite(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual DeleteResult DeleteOne(IClientSessionHandle session, BsonDocument filter, DeleteOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return DeleteOne(filter, options, (requests, bulkWriteOptions) => BulkWrite(session, requests, bulkWriteOptions, cancellationToken));
        }

        private DeleteResult DeleteOne(BsonDocument filter, DeleteOptions options, Func<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions, BulkWriteResult> bulkWrite)
        {
            Ensure.IsNotNull(filter, nameof(filter));
            options = options ?? new DeleteOptions();

            var model = new DeleteOneModel<TDocument>(filter)
            {
                Collation = options.Collation,
                Hint = options.Hint
            };
            try
            {
                var bulkWriteOptions = new BulkWriteOptions
                {
                    Comment = options.Comment,
                    Let = options.Let,
                    Timeout = options.Timeout
                };
                var result = bulkWrite(new[] { model }, bulkWriteOptions);
                return DeleteResult.FromCore(result);
            }
            catch (MongoBulkWriteException<TDocument> ex)
            {
                throw MongoWriteException.FromBulkWriteException(ex);
            }
        }

        public virtual Task<DeleteResult> DeleteOneAsync(BsonDocument filter, CancellationToken cancellationToken = default(CancellationToken))
        {
            return DeleteOneAsync(filter, null, cancellationToken);
        }

        public virtual Task<DeleteResult> DeleteOneAsync(BsonDocument filter, DeleteOptions options, CancellationToken cancellationToken = default(CancellationToken))
        {
            return DeleteOneAsync(filter, options, (requests, bulkWriteOptions) => BulkWriteAsync(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual Task<DeleteResult> DeleteOneAsync(IClientSessionHandle session, BsonDocument filter, DeleteOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return DeleteOneAsync(filter, options, (requests, bulkWriteOptions) => BulkWriteAsync(session, requests, bulkWriteOptions, cancellationToken));
        }

        private async Task<DeleteResult> DeleteOneAsync(BsonDocument filter, DeleteOptions options, Func<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions, Task<BulkWriteResult<TDocument>>> bulkWriteAsync)
        {
            Ensure.IsNotNull(filter, nameof(filter));
            options = options ?? new DeleteOptions();

            var model = new DeleteOneModel<TDocument>(filter)
            {
                Collation = options.Collation,
                Hint = options.Hint
            };
            try
            {
                var bulkWriteOptions = new BulkWriteOptions
                {
                    Comment = options.Comment,
                    Let = options.Let,
                    Timeout = options.Timeout
                };
                var result = await bulkWriteAsync(new[] { model }, bulkWriteOptions).ConfigureAwait(false);
                return DeleteResult.FromCore(result);
            }
            catch (MongoBulkWriteException<TDocument> ex)
            {
                throw MongoWriteException.FromBulkWriteException(ex);
            }
        }

        public virtual IAsyncCursor<BsonValue> Distinct(string field, BsonDocument filter, DistinctOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual IAsyncCursor<BsonValue> Distinct(IClientSessionHandle session, string field, BsonDocument filter, DistinctOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public abstract Task<IAsyncCursor<BsonValue>> DistinctAsync(string field, BsonDocument filter, DistinctOptions options = null, CancellationToken cancellationToken = default(CancellationToken));

        public virtual Task<IAsyncCursor<BsonValue>> DistinctAsync(IClientSessionHandle session, string field, BsonDocument filter, DistinctOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual long EstimatedDocumentCount(EstimatedDocumentCountOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual Task<long> EstimatedDocumentCountAsync(EstimatedDocumentCountOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual IAsyncCursor<TResult> FindSync<TResult>(BsonDocument filter, IBsonSerializer<TResult> resultSerializer, FindOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual IAsyncCursor<TResult> FindSync<TResult>(IClientSessionHandle session, BsonDocument filter, IBsonSerializer<TResult> resultSerializer, FindOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public abstract Task<IAsyncCursor<TResult>> FindAsync<TResult>(BsonDocument filter, IBsonSerializer<TResult> resultSerializer, FindOptions options = null, CancellationToken cancellationToken = default(CancellationToken));

        public virtual Task<IAsyncCursor<TResult>> FindAsync<TResult>(IClientSessionHandle session, BsonDocument filter, IBsonSerializer<TResult> resultSerializer, FindOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual TResult FindOneAndDelete<TResult>(BsonDocument filter, IBsonSerializer<TResult> resultSerializer, FindOneAndDeleteOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual TResult FindOneAndDelete<TResult>(IClientSessionHandle session, BsonDocument filter, IBsonSerializer<TResult> resultSerializer, FindOneAndDeleteOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public abstract Task<TResult> FindOneAndDeleteAsync<TResult>(BsonDocument filter, IBsonSerializer<TResult> resultSerializer, FindOneAndDeleteOptions options = null, CancellationToken cancellationToken = default(CancellationToken));

        public virtual Task<TResult> FindOneAndDeleteAsync<TResult>(IClientSessionHandle session, BsonDocument filter, IBsonSerializer<TResult> resultSerializer, FindOneAndDeleteOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual TResult FindOneAndReplace<TResult>(BsonDocument filter, TDocument replacement, IBsonSerializer<TResult> resultSerializer, FindOneAndReplaceOptions options = null, CancellationToken cancellationToken = default(CancellationToken))

        {
            throw new NotImplementedException();
        }

        public virtual TResult FindOneAndReplace<TResult>(IClientSessionHandle session, BsonDocument filter, TDocument replacement, IBsonSerializer<TResult> resultSerializer, FindOneAndReplaceOptions options = null, CancellationToken cancellationToken = default(CancellationToken))

        {
            throw new NotImplementedException();
        }

        public abstract Task<TResult> FindOneAndReplaceAsync<TResult>(BsonDocument filter, TDocument replacement, IBsonSerializer<TResult> resultSerializer, FindOneAndReplaceOptions options = null, CancellationToken cancellationToken = default(CancellationToken));

        public virtual Task<TResult> FindOneAndReplaceAsync<TResult>(IClientSessionHandle session, BsonDocument filter, TDocument replacement, IBsonSerializer<TResult> resultSerializer, FindOneAndReplaceOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual TResult FindOneAndUpdate<TResult>(BsonDocument filter, UpdateDefinition<TDocument> update, IBsonSerializer<TResult> resultSerializer, FindOneAndUpdateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual TResult FindOneAndUpdate<TResult>(IClientSessionHandle session, BsonDocument filter, UpdateDefinition<TDocument> update, IBsonSerializer<TResult> resultSerializer, FindOneAndUpdateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public abstract Task<TResult> FindOneAndUpdateAsync<TResult>(BsonDocument filter, UpdateDefinition<TDocument> update, IBsonSerializer<TResult> resultSerializer, FindOneAndUpdateOptions options = null, CancellationToken cancellationToken = default(CancellationToken));

        public virtual Task<TResult> FindOneAndUpdateAsync<TResult>(IClientSessionHandle session, BsonDocument filter, UpdateDefinition<TDocument> update, IBsonSerializer<TResult> resultSerializer, FindOneAndUpdateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException();
        }

        public virtual void InsertOne(TDocument document, InsertOneOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            InsertOne(document, options, (requests, bulkWriteOptions) => BulkWrite(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual void InsertOne(IClientSessionHandle session, TDocument document, InsertOneOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            InsertOne(document, options, (requests, bulkWriteOptions) => BulkWrite(session, requests, bulkWriteOptions, cancellationToken));
        }

        private void InsertOne(TDocument document, InsertOneOptions options, Action<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions> bulkWrite)
        {
            Ensure.IsNotNull((object)document, "document");

            var model = new InsertOneModel<TDocument>(document);
            try
            {
                var bulkWriteOptions = options == null ? null : new BulkWriteOptions
                {
                    BypassDocumentValidation = options.BypassDocumentValidation,
                    Comment = options.Comment,
                    Timeout = options.Timeout
                };
                bulkWrite(new[] { model }, bulkWriteOptions);
            }
            catch (MongoBulkWriteException<TDocument> ex)
            {
                throw MongoWriteException.FromBulkWriteException(ex);
            }
        }

        [Obsolete("Use the new overload of InsertOneAsync with an InsertOneOptions parameter instead.")]
        public virtual Task InsertOneAsync(TDocument document, CancellationToken _cancellationToken)
        {
            return InsertOneAsync(document, null, _cancellationToken);
        }

        public virtual Task InsertOneAsync(TDocument document, InsertOneOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return InsertOneAsync(document, options, (requests, bulkWriteOptions) => BulkWriteAsync(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual Task InsertOneAsync(IClientSessionHandle session, TDocument document, InsertOneOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return InsertOneAsync(document, options, (requests, bulkWriteOptions) => BulkWriteAsync(session, requests, bulkWriteOptions, cancellationToken));
        }

        private async Task InsertOneAsync(TDocument document, InsertOneOptions options, Func<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions, Task> bulkWriteAsync)
        {
            Ensure.IsNotNull((object)document, "document");

            var model = new InsertOneModel<TDocument>(document);
            try
            {
                var bulkWriteOptions = options == null ? null : new BulkWriteOptions
                {
                    BypassDocumentValidation = options.BypassDocumentValidation,
                    Comment = options.Comment,
                    Timeout = options.Timeout
                };
                await bulkWriteAsync(new[] { model }, bulkWriteOptions).ConfigureAwait(false);
            }
            catch (MongoBulkWriteException<TDocument> ex)
            {
                throw MongoWriteException.FromBulkWriteException(ex);
            }
        }

        public virtual void InsertMany(IEnumerable<TDocument> documents, InsertManyOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            InsertMany(documents, options, (requests, bulkWriteOptions) => BulkWrite(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual void InsertMany(IClientSessionHandle session, IEnumerable<TDocument> documents, InsertManyOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            InsertMany(documents, options, (requests, bulkWriteOptions) => BulkWrite(session, requests, bulkWriteOptions, cancellationToken));
        }

        private void InsertMany(IEnumerable<TDocument> documents, InsertManyOptions options, Action<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions> bulkWrite)
        {
            Ensure.IsNotNull(documents, nameof(documents));

            var models = documents.Select(x => new InsertOneModel<TDocument>(x));
            BulkWriteOptions bulkWriteOptions = options == null ? null : new BulkWriteOptions
            {
                BypassDocumentValidation = options.BypassDocumentValidation,
                Comment = options.Comment,
                IsOrdered = options.IsOrdered,
                Timeout = options.Timeout
            };
            bulkWrite(models, bulkWriteOptions);
        }

        public virtual Task InsertManyAsync(IEnumerable<TDocument> documents, InsertManyOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return InsertManyAsync(documents, options, (requests, bulkWriteOptions) => BulkWriteAsync(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual Task InsertManyAsync(IClientSessionHandle session, IEnumerable<TDocument> documents, InsertManyOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return InsertManyAsync(documents, options, (requests, bulkWriteOptions) => BulkWriteAsync(session, requests, bulkWriteOptions, cancellationToken));
        }

        private Task InsertManyAsync(IEnumerable<TDocument> documents, InsertManyOptions options, Func<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions, Task> bulkWriteAsync)
        {
            Ensure.IsNotNull(documents, nameof(documents));

            var models = documents.Select(x => new InsertOneModel<TDocument>(x));
            var bulkWriteOptions = options == null ? null : new BulkWriteOptions
            {
                BypassDocumentValidation = options.BypassDocumentValidation,
                Comment = options.Comment,
                IsOrdered = options.IsOrdered,
                Timeout = options.Timeout
            };
            return bulkWriteAsync(models, bulkWriteOptions);
        }

        public virtual ReplaceOneResult ReplaceOne(BsonDocument filter, TDocument replacement, ReplaceOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return ReplaceOne(filter, replacement, options, (requests, bulkWriteOptions) => BulkWrite(requests, bulkWriteOptions, cancellationToken));
        }

        [Obsolete("Use the overload that takes a ReplaceOptions instead of an UpdateOptions.")]
        public virtual ReplaceOneResult ReplaceOne(BsonDocument filter, TDocument replacement, UpdateOptions options, CancellationToken cancellationToken = default(CancellationToken))
        {
            return ReplaceOne(filter, replacement, ReplaceOptions.From(options), (requests, bulkWriteOptions) => BulkWrite(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual ReplaceOneResult ReplaceOne(IClientSessionHandle session, BsonDocument filter, TDocument replacement, ReplaceOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return ReplaceOne(filter, replacement, options, (requests, bulkWriteOptions) => BulkWrite(session, requests, bulkWriteOptions, cancellationToken));
        }

        [Obsolete("Use the overload that takes a ReplaceOptions instead of an UpdateOptions.")]
        public virtual ReplaceOneResult ReplaceOne(IClientSessionHandle session, BsonDocument filter, TDocument replacement, UpdateOptions options, CancellationToken cancellationToken = default(CancellationToken))
        {
            return ReplaceOne(filter, replacement, ReplaceOptions.From(options), (requests, bulkWriteOptions) => BulkWrite(session, requests, bulkWriteOptions, cancellationToken));
        }

        private ReplaceOneResult ReplaceOne(BsonDocument filter, TDocument replacement, ReplaceOptions options, Func<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions, BulkWriteResult<TDocument>> bulkWrite)
        {
            Ensure.IsNotNull(filter, nameof(filter));
            Ensure.IsNotNull((object)replacement, "replacement");

            options ??= new ReplaceOptions();
            var model = new ReplaceOneModel<TDocument>(filter, replacement)
            {
                Collation = options.Collation,
                Hint = options.Hint,
                IsUpsert = options.IsUpsert
            };

            if (options is ReplaceOptions<TDocument> re)
            {
                model.Sort = re.Sort;
            }

            try
            {
                var bulkWriteOptions = new BulkWriteOptions
                {
                    BypassDocumentValidation = options.BypassDocumentValidation,
                    Comment = options.Comment,
                    Let = options.Let,
                    Timeout = options.Timeout
                };
                var result = bulkWrite(new[] { model }, bulkWriteOptions);
                return ReplaceOneResult.FromCore(result);
            }
            catch (MongoBulkWriteException<TDocument> ex)
            {
                throw MongoWriteException.FromBulkWriteException(ex);
            }
        }

        public virtual Task<ReplaceOneResult> ReplaceOneAsync(BsonDocument filter, TDocument replacement, ReplaceOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return ReplaceOneAsync(filter, replacement, options, (requests, bulkWriteOptions) => BulkWriteAsync(requests, bulkWriteOptions, cancellationToken));
        }

        [Obsolete("Use the overload that takes a ReplaceOptions instead of an UpdateOptions.")]
        public virtual Task<ReplaceOneResult> ReplaceOneAsync(BsonDocument filter, TDocument replacement, UpdateOptions options, CancellationToken cancellationToken = default(CancellationToken))
        {
            return ReplaceOneAsync(filter, replacement, ReplaceOptions.From(options), (requests, bulkWriteOptions) => BulkWriteAsync(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual Task<ReplaceOneResult> ReplaceOneAsync(IClientSessionHandle session, BsonDocument filter, TDocument replacement, ReplaceOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return ReplaceOneAsync(filter, replacement, options, (requests, bulkWriteOptions) => BulkWriteAsync(session, requests, bulkWriteOptions, cancellationToken));
        }

        [Obsolete("Use the overload that takes a ReplaceOptions instead of an UpdateOptions.")]
        public virtual Task<ReplaceOneResult> ReplaceOneAsync(IClientSessionHandle session, BsonDocument filter, TDocument replacement, UpdateOptions options, CancellationToken cancellationToken = default(CancellationToken))
        {
            return ReplaceOneAsync(filter, replacement, ReplaceOptions.From(options), (requests, bulkWriteOptions) => BulkWriteAsync(session, requests, bulkWriteOptions, cancellationToken));
        }

        private async Task<ReplaceOneResult> ReplaceOneAsync(BsonDocument filter, TDocument replacement, ReplaceOptions options,
            Func<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions, Task<BulkWriteResult<TDocument>>> bulkWriteAsync)
        {
            Ensure.IsNotNull(filter, nameof(filter));
            Ensure.IsNotNull((object)replacement, "replacement");

            options ??= new ReplaceOptions();
            var model = new ReplaceOneModel<TDocument>(filter, replacement)
            {
                Collation = options.Collation,
                Hint = options.Hint,
                IsUpsert = options.IsUpsert
            };

            if (options is ReplaceOptions<TDocument> re)
            {
                model.Sort = re.Sort;
            }

            try
            {
                var bulkWriteOptions = new BulkWriteOptions
                {
                    BypassDocumentValidation = options.BypassDocumentValidation,
                    Comment = options.Comment,
                    Let = options.Let,
                    Timeout = options.Timeout
                };
                var result = await bulkWriteAsync(new[] { model }, bulkWriteOptions).ConfigureAwait(false);
                return ReplaceOneResult.FromCore(result);
            }
            catch (MongoBulkWriteException<TDocument> ex)
            {
                throw MongoWriteException.FromBulkWriteException(ex);
            }
        }

        public virtual UpdateResult UpdateMany(BsonDocument filter, UpdateDefinition<TDocument> update, UpdateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return UpdateMany(filter, update, options, (requests, bulkWriteOptions) => BulkWrite(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual UpdateResult UpdateMany(IClientSessionHandle session, BsonDocument filter, UpdateDefinition<TDocument> update, UpdateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return UpdateMany(filter, update, options, (requests, bulkWriteOptions) => BulkWrite(session, requests, bulkWriteOptions, cancellationToken));
        }

        private UpdateResult UpdateMany(BsonDocument filter, UpdateDefinition<TDocument> update, UpdateOptions options, Func<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions, BulkWriteResult<TDocument>> bulkWrite)
        {
            Ensure.IsNotNull(filter, nameof(filter));
            Ensure.IsNotNull(update, nameof(update));

            options = options ?? new UpdateOptions();
            var model = new UpdateManyModel<TDocument>(filter, update)
            {
                ArrayFilters = options.ArrayFilters,
                Collation = options.Collation,
                Hint = options.Hint,
                IsUpsert = options.IsUpsert
            };

            try
            {
                var bulkWriteOptions = new BulkWriteOptions
                {
                    BypassDocumentValidation = options.BypassDocumentValidation,
                    Comment = options.Comment,
                    Let = options.Let,
                    Timeout = options.Timeout
                };
                var result = bulkWrite(new[] { model }, bulkWriteOptions);
                return UpdateResult.FromCore(result);
            }
            catch (MongoBulkWriteException<TDocument> ex)
            {
                throw MongoWriteException.FromBulkWriteException(ex);
            }
        }

        public virtual Task<UpdateResult> UpdateManyAsync(BsonDocument filter, UpdateDefinition<TDocument> update, UpdateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return UpdateManyAsync(filter, update, options, (requests, bulkWriteOptions) => BulkWriteAsync(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual Task<UpdateResult> UpdateManyAsync(IClientSessionHandle session, BsonDocument filter, UpdateDefinition<TDocument> update, UpdateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return UpdateManyAsync(filter, update, options, (requests, bulkWriteOptions) => BulkWriteAsync(session, requests, bulkWriteOptions, cancellationToken));
        }

        private async Task<UpdateResult> UpdateManyAsync(BsonDocument filter, UpdateDefinition<TDocument> update, UpdateOptions options, Func<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions, Task<BulkWriteResult<TDocument>>> bulkWriteAsync)
        {
            Ensure.IsNotNull(filter, nameof(filter));
            Ensure.IsNotNull(update, nameof(update));

            options = options ?? new UpdateOptions();
            var model = new UpdateManyModel<TDocument>(filter, update)
            {
                ArrayFilters = options.ArrayFilters,
                Collation = options.Collation,
                Hint = options.Hint,
                IsUpsert = options.IsUpsert
            };

            try
            {
                var bulkWriteOptions = new BulkWriteOptions
                {
                    BypassDocumentValidation = options.BypassDocumentValidation,
                    Comment = options.Comment,
                    Let = options.Let,
                    Timeout = options.Timeout
                };
                var result = await bulkWriteAsync(new[] { model }, bulkWriteOptions).ConfigureAwait(false);
                return UpdateResult.FromCore(result);
            }
            catch (MongoBulkWriteException<TDocument> ex)
            {
                throw MongoWriteException.FromBulkWriteException(ex);
            }
        }

        public virtual UpdateResult UpdateOne(BsonDocument filter, UpdateDefinition<TDocument> update, UpdateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return UpdateOne(filter, update, options, (requests, bulkWriteOptions) => BulkWrite(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual UpdateResult UpdateOne(IClientSessionHandle session, BsonDocument filter, UpdateDefinition<TDocument> update, UpdateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return UpdateOne(filter, update, options, (requests, bulkWriteOptions) => BulkWrite(session, requests, bulkWriteOptions, cancellationToken));
        }

        private UpdateResult UpdateOne(BsonDocument filter, UpdateDefinition<TDocument> update, UpdateOptions options, Func<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions, BulkWriteResult<TDocument>> bulkWrite)
        {
            Ensure.IsNotNull(filter, nameof(filter));
            Ensure.IsNotNull(update, nameof(update));

            options ??= new UpdateOptions();
            var model = new UpdateOneModel<TDocument>(filter, update)
            {
                ArrayFilters = options.ArrayFilters,
                Collation = options.Collation,
                Hint = options.Hint,
                IsUpsert = options.IsUpsert
            };

            if (options is UpdateOptions<TDocument> uo)
            {
                model.Sort = uo.Sort;
            }

            try
            {
                var bulkWriteOptions = new BulkWriteOptions
                {
                    BypassDocumentValidation = options.BypassDocumentValidation,
                    Comment = options.Comment,
                    Let = options.Let,
                    Timeout = options.Timeout
                };
                var result = bulkWrite(new[] { model }, bulkWriteOptions);
                return UpdateResult.FromCore(result);
            }
            catch (MongoBulkWriteException<TDocument> ex)
            {
                throw MongoWriteException.FromBulkWriteException(ex);
            }
        }

        public virtual Task<UpdateResult> UpdateOneAsync(BsonDocument filter, UpdateDefinition<TDocument> update, UpdateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return UpdateOneAsync(filter, update, options, (requests, bulkWriteOptions) => BulkWriteAsync(requests, bulkWriteOptions, cancellationToken));
        }

        public virtual Task<UpdateResult> UpdateOneAsync(IClientSessionHandle session, BsonDocument filter, UpdateDefinition<TDocument> update, UpdateOptions options = null, CancellationToken cancellationToken = default(CancellationToken))
        {
            return UpdateOneAsync(filter, update, options, (requests, bulkWriteOptions) => BulkWriteAsync(session, requests, bulkWriteOptions, cancellationToken));
        }

        private async Task<UpdateResult> UpdateOneAsync(BsonDocument filter, UpdateDefinition<TDocument> update, UpdateOptions options, Func<IEnumerable<WriteModel<TDocument>>, BulkWriteOptions, Task<BulkWriteResult<TDocument>>> bulkWriteAsync)
        {
            Ensure.IsNotNull(filter, nameof(filter));
            Ensure.IsNotNull(update, nameof(update));

            options ??= new UpdateOptions();
            var model = new UpdateOneModel<TDocument>(filter, update)
            {
                ArrayFilters = options.ArrayFilters,
                Collation = options.Collation,
                Hint = options.Hint,
                IsUpsert = options.IsUpsert
            };

            if (options is UpdateOptions<TDocument> uo)
            {
                model.Sort = uo.Sort;
            }

            try
            {
                var bulkWriteOptions = new BulkWriteOptions
                {
                    BypassDocumentValidation = options.BypassDocumentValidation,
                    Comment = options.Comment,
                    Let = options.Let,
                    Timeout = options.Timeout
                };
                var result = await bulkWriteAsync(new[] { model }, bulkWriteOptions).ConfigureAwait(false);
                return UpdateResult.FromCore(result);
            }
            catch (MongoBulkWriteException<TDocument> ex)
            {
                throw MongoWriteException.FromBulkWriteException(ex);
            }
        }

        public virtual IChangeStreamCursor<TResult> Watch<TResult>(
            IReadOnlyList<BsonDocument> pipeline,
            IBsonSerializer<TResult> resultSerializer,
            ChangeStreamOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException(); // implemented by subclasses
        }

        public virtual IChangeStreamCursor<TResult> Watch<TResult>(
            IClientSessionHandle session,
            IReadOnlyList<BsonDocument> pipeline,
            IBsonSerializer<TResult> resultSerializer,
            ChangeStreamOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException(); // implemented by subclasses
        }

        public virtual Task<IChangeStreamCursor<TResult>> WatchAsync<TResult>(
            IReadOnlyList<BsonDocument> pipeline,
            IBsonSerializer<TResult> resultSerializer,
            ChangeStreamOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException(); // implemented by subclasses
        }

        public virtual Task<IChangeStreamCursor<TResult>> WatchAsync<TResult>(
            IClientSessionHandle session,
            IReadOnlyList<BsonDocument> pipeline,
            IBsonSerializer<TResult> resultSerializer,
            ChangeStreamOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            throw new NotImplementedException(); // implemented by subclasses
        }

        public virtual IMongoCollection<TDocument> WithReadConcern(ReadConcern readConcern)
        {
            throw new NotImplementedException();
        }

        public abstract IMongoCollection<TDocument> WithReadPreference(ReadPreference readPreference);

        public abstract IMongoCollection<TDocument> WithWriteConcern(WriteConcern writeConcern);
    }
}
