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

using System.Threading;
using System.Threading.Tasks;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Whippet.Core.Misc;

namespace MongoDB.Whippet
{
    /// <summary>
    /// A source that can ask the server for no more documents than a caller is going to look at.
    /// </summary>
    internal interface ILimitableCursorSource<TDocument> : IAsyncCursorSource<TDocument>
    {
        IAsyncCursorSource<BsonDocument> ForAny();
        IAsyncCursorSource<TDocument> ForFirst();
        IAsyncCursorSource<TDocument> ForSingle();
    }

    /// <summary>
    /// A find that runs each time a cursor is asked for.
    /// </summary>
    internal sealed class FindCursorSource<TDocument, TResult> : ILimitableCursorSource<TResult>
    {
        private readonly IMongoCollection<TDocument> _collection;
        private readonly FilterDefinition<TDocument> _filter;
        private readonly FindOptions _options;
        private readonly IBsonSerializer<TResult> _resultSerializer;
        private readonly IClientSessionHandle _session;

        // takes over the options (null if there are none): the caller must not change them afterwards
        public FindCursorSource(
            IClientSessionHandle session,
            IMongoCollection<TDocument> collection,
            FilterDefinition<TDocument> filter,
            IBsonSerializer<TResult> resultSerializer,
            FindOptions options)
        {
            _session = session; // can be null
            _collection = Ensure.IsNotNull(collection, nameof(collection));
            _filter = Ensure.IsNotNull(filter, nameof(filter));
            _resultSerializer = resultSerializer;
            _options = options; // can be null
        }

        public IAsyncCursorSource<BsonDocument> ForAny()
        {
            var options = CopyOptions();
            options.Limit = 1;
            options.Projection = new BsonDocument("_id", 1);
            return new FindCursorSource<TDocument, BsonDocument>(_session, _collection, _filter, BsonDocumentSerializer.Instance, options);
        }

        public IAsyncCursorSource<TResult> ForFirst() => WithLimit(1);

        // two documents are enough to see that there is more than one
        public IAsyncCursorSource<TResult> ForSingle() => _options?.Limit == null || _options.Limit > 2 ? WithLimit(2) : this;

        public IAsyncCursor<TResult> ToCursor(CancellationToken cancellationToken = default) =>
            _session == null
                ? _collection.FindSync(_filter, _resultSerializer, _options, cancellationToken)
                : _collection.FindSync(_session, _filter, _resultSerializer, _options, cancellationToken);

        public Task<IAsyncCursor<TResult>> ToCursorAsync(CancellationToken cancellationToken = default) =>
            _session == null
                ? _collection.FindAsync(_filter, _resultSerializer, _options, cancellationToken)
                : _collection.FindAsync(_session, _filter, _resultSerializer, _options, cancellationToken);

        private FindOptions CopyOptions() => _options?.Clone() ?? new FindOptions();

        private FindCursorSource<TDocument, TResult> WithLimit(int limit)
        {
            var options = CopyOptions();
            options.Limit = limit;
            return new FindCursorSource<TDocument, TResult>(_session, _collection, _filter, _resultSerializer, options);
        }
    }
}
