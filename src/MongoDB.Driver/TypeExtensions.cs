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
using MongoDB.Bson;

namespace MongoDB.Whippet
{
    internal static class TypeExtensions
    {
        public static bool ImplementsIEnumerable(this Type type, out Type itemType)
        {
            if (TryGetIEnumerableGenericInterface(type, out var ienumerableType))
            {
                itemType = ienumerableType.GetGenericArguments()[0];
                return true;
            }

            itemType = null;
            return false;
        }

        public static bool IsConvertibleToEnum(this Type type)
        {
            return
                type == typeof(sbyte) ||
                type == typeof(short) ||
                type == typeof(int) ||
                type == typeof(long) ||
                type == typeof(byte) ||
                type == typeof(ushort) ||
                type == typeof(uint) ||
                type == typeof(ulong) ||
                type == typeof(Enum) ||
                type == typeof(string);
        }

        public static bool IsNullable(this Type type, out Type valueType)
        {
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Nullable<>))
            {
                valueType = type.GetGenericArguments()[0];
                return true;
            }

            valueType = null;
            return false;
        }

        public static bool IsNullableEnum(this Type type, out Type enumType)
        {
            if (type.IsNullable(out var valueType) && valueType.IsEnum)
            {
                enumType = valueType;
                return true;
            }

            enumType = null;
            return false;
        }

        public static bool IsNumeric(this Type type)
        {
            return
                type == typeof(byte) ||
                type == typeof(sbyte) ||
                type == typeof(short) ||
                type == typeof(ushort) ||
                type == typeof(int) ||
                type == typeof(uint) ||
                type == typeof(long) ||
                type == typeof(ulong) ||
                type == typeof(double) ||
                type == typeof(float) ||
                type == typeof(decimal) ||
                type == typeof(Decimal128);
        }

        private static bool TryGetGenericInterface(this Type type, Type genericInterfaceDefintion, out Type genericInterface)
        {
            genericInterface =
                type.IsConstructedGenericType && type.GetGenericTypeDefinition() == genericInterfaceDefintion ?
                    type :
                    type.GetInterfaces().FirstOrDefault(i => i.IsConstructedGenericType && i.GetGenericTypeDefinition() == genericInterfaceDefintion);
            return genericInterface != null;
        }

        private static bool TryGetIEnumerableGenericInterface(this Type type, out Type ienumerableGenericInterface)
            => TryGetGenericInterface(type, typeof(IEnumerable<>), out ienumerableGenericInterface);
    }
}
