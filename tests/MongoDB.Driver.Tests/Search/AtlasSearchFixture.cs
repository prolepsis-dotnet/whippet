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

namespace MongoDB.Whippet.Tests.Search
{
    /// <summary>
    /// Shared XUnit fixture that owns the client of the Atlas Search index tests. Bound to test classes via
    /// <see cref="AtlasSearchCollection"/>.
    /// </summary>
    public sealed class AtlasSearchFixture : IDisposable
    {
        public AtlasSearchFixture()
        {
            // The fixture must be tolerant of missing env vars so xUnit can skip individual
            // tests via RequireEnvironment.Check() rather than failing the whole collection setup.
            var atlasSearchUri = Environment.GetEnvironmentVariable("ATLAS_SEARCH_URI");
            if (string.IsNullOrEmpty(atlasSearchUri))
            {
                return;
            }

            var settings = MongoClientSettings.FromConnectionString(atlasSearchUri);
            settings.ClusterSource = DisposingClusterSource.Instance;

            Client = new MongoClient(settings);
        }

        public IMongoClient Client { get; }

        public void Dispose() => Client?.Dispose();
    }
}
