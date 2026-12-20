using NordvikManager.Application.Exceptions;
using NordvikManager.Services.Implementations.ActionSteps;
using System;
using System.Linq;
using Xunit;

namespace NordvikManager.Tests.Services.Implementations.ActionSteps
{
    // The Folder step's Ids take what earlier steps give: one id, a typed list, or a JSON list.
    public class FolderStepDefinitionTests
    {
        private static readonly Guid A = Guid.Parse("11111111-1111-1111-1111-111111111111");
        private static readonly Guid B = Guid.Parse("22222222-2222-2222-2222-222222222222");

        [Theory]
        [InlineData("11111111-1111-1111-1111-111111111111")]
        [InlineData("11111111-1111-1111-1111-111111111111, 22222222-2222-2222-2222-222222222222")]
        [InlineData("11111111-1111-1111-1111-111111111111;22222222-2222-2222-2222-222222222222")]
        [InlineData("11111111-1111-1111-1111-111111111111\n22222222-2222-2222-2222-222222222222")]
        [InlineData("[\"11111111-1111-1111-1111-111111111111\", \"22222222-2222-2222-2222-222222222222\"]")]
        [InlineData("[{\"id\": \"11111111-1111-1111-1111-111111111111\"}, {\"Id\": \"22222222-2222-2222-2222-222222222222\"}]")]
        [InlineData("{\"id\": \"11111111-1111-1111-1111-111111111111\"}")]
        public void ParseIds_ReadsTheIds_InEveryForm(string text)
        {
            var ids = FolderStepDefinition.ParseIds(text);

            Assert.Equal(A, ids[0]);
            Assert.All(ids, id => Assert.Contains(id, new[] { A, B }));
        }

        [Theory]
        [InlineData(null, "'Ids' is required")]
        [InlineData("  ", "'Ids' is required")]
        [InlineData("[]", "'Ids' is required")]
        [InlineData("[1, ", "not a valid list")]
        [InlineData("goblin", "'goblin' is not an id")]
        public void ParseIds_Refuses_WhatIsntAList(string? text, string message)
        {
            var e = Assert.Throws<ActionProcessException>(() => FolderStepDefinition.ParseIds(text));
            Assert.Contains(message, e.Message);
        }

        [Fact]
        public void ParseIds_Refuses_TooManyAtOnce()
        {
            var many = string.Join(",", Enumerable.Range(0, 501).Select(_ => Guid.NewGuid()));
            Assert.Throws<ActionProcessException>(() => FolderStepDefinition.ParseIds(many));
        }
    }
}
