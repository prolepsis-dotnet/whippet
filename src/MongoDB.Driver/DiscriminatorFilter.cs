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
using System.Linq;
using MongoDB.Bson;
using MongoDB.Bson.Serialization.Conventions;

namespace MongoDB.Whippet
{
    internal static class DiscriminatorFilter
    {
        public static BsonDocument TypeIs(string discriminatorFieldName, IDiscriminatorConvention discriminatorConvention, Type nominalType, Type actualType)
        {
            return discriminatorConvention switch
            {
                IHierarchicalDiscriminatorConvention hierarchicalDiscriminatorConvention => TypeIs(discriminatorFieldName, hierarchicalDiscriminatorConvention, nominalType, actualType),
                IScalarDiscriminatorConvention scalarDiscriminatorConvention => TypeIs(discriminatorFieldName, scalarDiscriminatorConvention, actualType),
                _ => throw new NotSupportedException("OfType is not supported with the configured discriminator convention.")
            };
        }

        private static BsonDocument TypeIs(string discriminatorFieldName, IHierarchicalDiscriminatorConvention discriminatorConvention, Type nominalType, Type actualType)
        {
            var discriminator = discriminatorConvention.GetDiscriminator(nominalType, actualType);
            if (discriminator == null)
            {
                throw new NotSupportedException($"Discriminator value for type {BsonUtils.GetFriendlyTypeName(actualType)} is null which is not allowed with hierarchical discriminator conventions.");
            }

            var lastItem = discriminator is BsonArray array ? array.Last() : discriminator;
            return Eq(discriminatorFieldName, lastItem); // will match subclasses also
        }

        private static BsonDocument TypeIs(string discriminatorFieldName, IScalarDiscriminatorConvention discriminatorConvention, Type actualType)
        {
            var discriminators = discriminatorConvention.GetDiscriminatorsForTypeAndSubTypes(actualType);
            return discriminators.Length == 1 ?
                Eq(discriminatorFieldName, discriminators[0]) :
                new BsonDocument(discriminatorFieldName, new BsonDocument("$in", new BsonArray(discriminators)));
        }

        private static BsonDocument Eq(string fieldName, BsonValue value)
        {
            // without $eq the server matches a regular expression instead of comparing with it, and reads a document that starts with a "$" name as operators
            var needsExplicitEq =
                value is BsonRegularExpression ||
                (value is BsonDocument document && document.ElementCount > 0 && document.GetElement(0).Name.StartsWith("$", StringComparison.Ordinal));

            return new BsonDocument(fieldName, needsExplicitEq ? new BsonDocument("$eq", value) : value);
        }
    }
}
