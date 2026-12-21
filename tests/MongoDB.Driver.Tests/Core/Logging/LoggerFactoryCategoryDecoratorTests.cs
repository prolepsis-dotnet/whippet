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

using Microsoft.Extensions.Logging;
using MongoDB.Whippet.Core.Configuration;
using Moq;
using Xunit;

namespace MongoDB.Whippet.Core.Logging
{
    public class LoggerFactoryCategoryDecoratorTests
    {
        [Theory]
        [InlineData("MongoDB.Whippet.Core.Logging.LogCategories.Command", "MongoDB.Command")]
        [InlineData("MongoDB.Whippet.Core.Logging.LogCategories.NewCategory", "MongoDB.NewCategory")]
        [InlineData("MongoDB.Bson.SomeType", "MongoDB.Internal.SomeType")]
        [InlineData("MongoDB.Bson.Namespace.SomeType", "MongoDB.Internal.SomeType")]
        [InlineData("MongoDB.Whippet.SomeType", "MongoDB.Internal.SomeType")]
        [InlineData("MongoDB.Whippet.Namespace.SomeType", "MongoDB.Internal.SomeType")]
        [InlineData("MongoDB.Whippet.Core.SomeType", "MongoDB.Internal.SomeType")]
        [InlineData("MongoDB.Whippet.Core.Namespace.SomeType", "MongoDB.Internal.SomeType")]
        [InlineData("MongoDB.Bson.Tests.SomeType", "MongoDB.Tests.SomeType")]
        [InlineData("MongoDB.Bson.Tests.Namespace.SomeType", "MongoDB.Tests.SomeType")]
        [InlineData("MongoDB.Whippet.Tests.Namespace.SomeType", "MongoDB.Tests.SomeType")]
        [InlineData("MongoDB.Whippet.Core.Tests.SomeType", "MongoDB.Tests.SomeType")]
        [InlineData("MongoDB.Whippet.Core.Tests.NameSpace.SomeType", "MongoDB.Tests.SomeType")]
        [InlineData("MongoDB.Whippet.Core.TestHelpers.SomeType", "MongoDB.Tests.SomeType")]
        [InlineData("MongoDB.Whippet.Core.TestHelpers.NameSpace.SomeType", "MongoDB.Tests.SomeType")]
        [InlineData("MongoDB", "MongoDB")]
        [InlineData("Random", "Random")]
        internal void DecorateCategories_should_return_correct_category(string providedCategory, string expectedCategory)
        {
            var underlyingFactory = new Mock<ILoggerFactory>();
            var loggingSettings = new LoggingSettings(underlyingFactory.Object);
            var decoratedFactory = loggingSettings.ToInternalLoggerFactory();

            decoratedFactory.CreateLogger(providedCategory);
            underlyingFactory.Verify(f => f.CreateLogger(expectedCategory), Times.Once);
        }
    }
}
