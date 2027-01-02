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
using FluentAssertions;
using MongoDB.TestHelpers.XunitExtensions;
using Xunit;

namespace MongoDB.Whippet.Tests.Jira
{
    public class CSharp4220Tests
    {
        [Theory]
        [ParameterAttributeData]
        public void Documents_with_documents_of_type_NoPipelineInput_should_throw(
            [Values(0, 1, 2)] int count)
        {
            var documents = new NoPipelineInput[count];

            var exception = Record.Exception(() =>
                {
                    new EmptyPipelineDefinition<NoPipelineInput>()
                    .Documents(documents);
                });

            var argumentException = exception.Should().BeOfType<ArgumentException>().Subject;
            argumentException.ParamName.Should().Be("documents");
            argumentException.Message.Should().Contain("Documents cannot be of type NoPipelineInput.");
        }
    }
}
