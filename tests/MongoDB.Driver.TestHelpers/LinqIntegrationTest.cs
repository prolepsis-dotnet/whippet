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
using System.Linq.Expressions;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Whippet.Core.TestHelpers.XunitExtensions;
using MongoDB.Whippet.Linq.Linq3Implementation;
using MongoDB.Whippet.Linq.Linq3Implementation.Translators.ExpressionToExecutableQueryTranslators;
using Xunit.Abstractions;

namespace MongoDB.Whippet.Tests
{
    public abstract class LinqIntegrationTest<TFixture> : RenderingIntegrationTest<TFixture>
        where TFixture : MongoDatabaseFixture
    {
        public LinqIntegrationTest(TFixture fixture, Action<RequireServer> requireServerCheck = null)
            : base(fixture, requireServerCheck)
        {
        }

        // infers TProjection, which can be an anonymous type
        protected static ProjectionDefinition<TDocument, TProjection> CreateProjection<TDocument, TProjection>(Expression<Func<TDocument, TProjection>> expression)
        {
            return new ExpressionProjectionDefinition<TDocument, TProjection>(expression);
        }

        // in this overload the collection argument is used only to infer the TDocument type
        protected List<BsonDocument> Translate<TDocument, TResult>(IMongoCollection<TDocument> collection, IQueryable<TResult> queryable)
        {
            return Translate<TDocument, TResult>(queryable);
        }

        // in this overload the collection argument is used only to infer the TDocument type
        protected List<BsonDocument> Translate<TDocument, TResult>(IMongoCollection<TDocument> collection, IQueryable<TResult> queryable, out IBsonSerializer<TResult> outputSerializer)
        {
            return Translate<TDocument, TResult>(queryable, out outputSerializer);
        }

        // in this overload the database argument is used only to infer the NoPipelineInput type
        protected List<BsonDocument> Translate<TResult>(IMongoDatabase database, IQueryable<TResult> queryable)
        {
            return Translate<NoPipelineInput, TResult>(queryable);
        }

        protected List<BsonDocument> Translate<TDocument, TResult>(IQueryable<TResult> queryable)
        {
            return Translate<TDocument, TResult>(queryable, out _);
        }

        protected List<BsonDocument> Translate<TDocument, TResult>(IQueryable<TResult> queryable, out IBsonSerializer<TResult> outputSerializer)
        {
            var provider = (MongoQueryProvider<TDocument>)queryable.Provider;
            var translationOptions = provider.GetTranslationOptions();
            var executableQuery = ExpressionToExecutableQueryTranslator.Translate<TDocument, TResult>(provider, queryable.Expression, translationOptions);
            var stages = executableQuery.Pipeline.Ast.Stages;
            outputSerializer = (IBsonSerializer<TResult>)executableQuery.Pipeline.OutputSerializer;
            return stages.Select(s => s.Render().AsBsonDocument).ToList();
        }
    }
}
