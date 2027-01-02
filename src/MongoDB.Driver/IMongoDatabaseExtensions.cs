/* Copyright 2018-present MongoDB Inc.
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
using System.Threading;
using System.Threading.Tasks;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Whippet.Core.Misc;

namespace MongoDB.Whippet
{
    /// <summary>
    /// Extension methods on IMongoDatabase.
    /// </summary>
    public static class IMongoDatabaseExtensions
    {
        /// <summary>
        /// Runs an aggregation pipeline. The results are BSON documents.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>
        /// A cursor.
        /// </returns>
        public static IAsyncCursor<BsonDocument> Aggregate(
            this IMongoDatabase database,
            IReadOnlyList<BsonDocument> pipeline,
            AggregateOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            Ensure.IsNotNull(database, nameof(database));
            return database.Aggregate(pipeline, BsonDocumentSerializer.Instance, options, cancellationToken);
        }

        /// <summary>
        /// Runs an aggregation pipeline. The results are BSON documents.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="session">The session.</param>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>
        /// A cursor.
        /// </returns>
        public static IAsyncCursor<BsonDocument> Aggregate(
            this IMongoDatabase database,
            IClientSessionHandle session,
            IReadOnlyList<BsonDocument> pipeline,
            AggregateOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            Ensure.IsNotNull(database, nameof(database));
            Ensure.IsNotNull(session, nameof(session));
            return database.Aggregate(session, pipeline, BsonDocumentSerializer.Instance, options, cancellationToken);
        }

        /// <summary>
        /// Runs an aggregation pipeline. The results are BSON documents.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>
        /// A Task whose result is a cursor.
        /// </returns>
        public static Task<IAsyncCursor<BsonDocument>> AggregateAsync(
            this IMongoDatabase database,
            IReadOnlyList<BsonDocument> pipeline,
            AggregateOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            Ensure.IsNotNull(database, nameof(database));
            return database.AggregateAsync(pipeline, BsonDocumentSerializer.Instance, options, cancellationToken);
        }

        /// <summary>
        /// Runs an aggregation pipeline. The results are BSON documents.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="session">The session.</param>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>
        /// A Task whose result is a cursor.
        /// </returns>
        public static Task<IAsyncCursor<BsonDocument>> AggregateAsync(
            this IMongoDatabase database,
            IClientSessionHandle session,
            IReadOnlyList<BsonDocument> pipeline,
            AggregateOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            Ensure.IsNotNull(database, nameof(database));
            Ensure.IsNotNull(session, nameof(session));
            return database.AggregateAsync(session, pipeline, BsonDocumentSerializer.Instance, options, cancellationToken);
        }

        /// <summary>
        /// Watches changes on all collection in a database.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>
        /// A change stream.
        /// </returns>
        public static IChangeStreamCursor<ChangeStreamDocument<BsonDocument>> Watch(
            this IMongoDatabase database,
            ChangeStreamOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            Ensure.IsNotNull(database, nameof(database));
            return database.Watch([], options, cancellationToken);
        }

        /// <summary>
        /// Watches changes on all collection in a database.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="session">The session.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>
        /// A change stream.
        /// </returns>
        public static IChangeStreamCursor<ChangeStreamDocument<BsonDocument>> Watch(
            this IMongoDatabase database,
            IClientSessionHandle session,
            ChangeStreamOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            Ensure.IsNotNull(database, nameof(database));
            Ensure.IsNotNull(session, nameof(session));
            return database.Watch(session, [], options, cancellationToken);
        }

        /// <summary>
        /// Watches changes on all collection in a database.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>
        /// A change stream.
        /// </returns>
        public static Task<IChangeStreamCursor<ChangeStreamDocument<BsonDocument>>> WatchAsync(
            this IMongoDatabase database,
            ChangeStreamOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            Ensure.IsNotNull(database, nameof(database));
            return database.WatchAsync([], options, cancellationToken);
        }

        /// <summary>
        /// Watches changes on all collection in a database.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="session">The session.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>
        /// A change stream.
        /// </returns>
        public static Task<IChangeStreamCursor<ChangeStreamDocument<BsonDocument>>> WatchAsync(
            this IMongoDatabase database,
            IClientSessionHandle session,
            ChangeStreamOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            Ensure.IsNotNull(database, nameof(database));
            Ensure.IsNotNull(session, nameof(session));
            return database.WatchAsync(session, [], options, cancellationToken);
        }

        /// <summary>
        /// Watches changes on the database.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>
        /// A change stream.
        /// </returns>
        public static IChangeStreamCursor<ChangeStreamDocument<BsonDocument>> Watch(
            this IMongoDatabase database,
            IReadOnlyList<BsonDocument> pipeline,
            ChangeStreamOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            Ensure.IsNotNull(database, nameof(database));
            return database.Watch(pipeline, new ChangeStreamDocumentSerializer<BsonDocument>(BsonDocumentSerializer.Instance), options, cancellationToken);
        }

        /// <summary>
        /// Watches changes on the database.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="session">The session.</param>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>
        /// A change stream.
        /// </returns>
        public static IChangeStreamCursor<ChangeStreamDocument<BsonDocument>> Watch(
            this IMongoDatabase database,
            IClientSessionHandle session,
            IReadOnlyList<BsonDocument> pipeline,
            ChangeStreamOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            Ensure.IsNotNull(database, nameof(database));
            Ensure.IsNotNull(session, nameof(session));
            return database.Watch(session, pipeline, new ChangeStreamDocumentSerializer<BsonDocument>(BsonDocumentSerializer.Instance), options, cancellationToken);
        }

        /// <summary>
        /// Watches changes on the database.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>
        /// A Task whose result is a change stream.
        /// </returns>
        public static Task<IChangeStreamCursor<ChangeStreamDocument<BsonDocument>>> WatchAsync(
            this IMongoDatabase database,
            IReadOnlyList<BsonDocument> pipeline,
            ChangeStreamOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            Ensure.IsNotNull(database, nameof(database));
            return database.WatchAsync(pipeline, new ChangeStreamDocumentSerializer<BsonDocument>(BsonDocumentSerializer.Instance), options, cancellationToken);
        }

        /// <summary>
        /// Watches changes on the database.
        /// </summary>
        /// <param name="database">The database.</param>
        /// <param name="session">The session.</param>
        /// <param name="pipeline">The pipeline.</param>
        /// <param name="options">The options.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>
        /// A Task whose result is a change stream.
        /// </returns>
        public static Task<IChangeStreamCursor<ChangeStreamDocument<BsonDocument>>> WatchAsync(
            this IMongoDatabase database,
            IClientSessionHandle session,
            IReadOnlyList<BsonDocument> pipeline,
            ChangeStreamOptions options = null,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            Ensure.IsNotNull(database, nameof(database));
            Ensure.IsNotNull(session, nameof(session));
            return database.WatchAsync(session, pipeline, new ChangeStreamDocumentSerializer<BsonDocument>(BsonDocumentSerializer.Instance), options, cancellationToken);
        }
    }
}
