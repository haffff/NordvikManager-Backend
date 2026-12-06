using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using NordvikManager.Services.Agents.TokenFiles;
using Xunit;

namespace NordvikManager.Tests.Agents
{
    // The check an AI's token files go through (save_token_file): the token editor's schema,
    // with problems an AI can act on.
    public class TokenFileFormatTests
    {
        // From this file's own path: the tests may run from a build folder outside the repository.
        private static string RepoRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "")
        {
            var dir = new DirectoryInfo(Path.GetDirectoryName(here)!);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "NordvikManager.sln")))
                dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("Can't find the repository root.");
        }

        private static JsonNode Minimal() => JsonNode.Parse("""
            {
              "name": "goblin",
              "object": { "type": "image" },
              "additions": [
                {
                  "name": "hp_bar",
                  "type": "rect",
                  "width": 100, "height": 8, "fill": "green", "originX": "center",
                  "tokenData": {
                    "anchor": "bottom", "offsetY": 4, "maskGroup": "hp", "label": "HP",
                    "propDeps": [ { "expression": "FromTo(%hp%, 0, %maxHp%, 0, 100)", "objectProperty": "width", "type": "number", "source": "card" } ]
                  }
                }
              ],
              "editableProps": [ { "name": "hp", "dtoProperty": "hp", "label": "HP", "source": "card", "group": "hp" } ]
            }
            """)!;

        [Fact]
        public void Check_PassesTheBuiltInBasicsToken()
        {
            var basics = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "NordvikManager", "BuiltInAddons", "basics", "Resources", "token_generic.json")));

            Assert.Empty(TokenFileFormat.Check(basics));
        }

        // The token editor's example (a full character token) passes the editor's Ajv check:
        // it passes this one too. Checked when the frontend sits next to this repository.
        [Fact]
        public void Check_PassesTheTokenEditorsExample()
        {
            var example = Path.Combine(Path.GetDirectoryName(RepoRoot())!, "NordvikManagerFrontEnd", "src", "tokenTool", "fixtures", "token_character.json");
            if (!File.Exists(example))
                return;

            Assert.Empty(TokenFileFormat.Check(JsonNode.Parse(File.ReadAllText(example))));
        }

        [Fact]
        public void Check_PassesAMinimalTokenWithABar()
        {
            Assert.Empty(TokenFileFormat.Check(Minimal()));
        }

        [Fact]
        public void Check_NamesTheMissingRequiredFields()
        {
            var problems = TokenFileFormat.Check(JsonNode.Parse("""{ "additions": [] }"""));

            var problem = Assert.Single(problems, p => p.StartsWith("/:"));
            Assert.Contains("name", problem);
            Assert.Contains("object", problem);
        }

        [Fact]
        public void Check_SaysWhereAWrongValueIs()
        {
            var token = Minimal();
            token["editableProps"]![0]!["source"] = "everywhere";

            var problems = TokenFileFormat.Check(token);

            Assert.Contains(problems, p => p.StartsWith("/editableProps/0/source:"));
        }

        [Fact]
        public void Check_ExplainsARemovedField_WithTheSchemasOwnWords()
        {
            var token = Minimal();
            token["object"]!["clipShape"] = "circle";

            var problems = TokenFileFormat.Check(token);

            var problem = Assert.Single(problems, p => p.StartsWith("/object/clipShape:"));
            Assert.Contains("round picture", problem);
        }

        [Fact]
        public void Check_NamesAnUnknownField_AndWhatsAllowed()
        {
            var token = Minimal();
            token["additions"]![0]!["tokenData"]!["actions"] = JsonNode.Parse("""{ "onWiggle": { "Action": "x/y" } }""");

            var problem = Assert.Single(TokenFileFormat.Check(token));

            Assert.StartsWith("/additions/0/tokenData/actions/onWiggle: isn't a field here; allowed:", problem);
            Assert.Contains("onClick", problem);
        }

        [Fact]
        public void Check_SaysWhichRuleEachRuleProblemIsFor()
        {
            var token = Minimal();
            token["tokenData"] = JsonNode.Parse("""
                { "propDeps": [ { "dtoProperty": "hp", "objectProperty": "opacity", "type": "number", "source": "card",
                                  "rule": { "name": "FromTo", "arguments": { "valueMin": 0 } } } ] }
                """);

            var problems = TokenFileFormat.Check(token);

            Assert.Contains(problems, p => p.StartsWith("/tokenData/propDeps/0/rule/arguments: (if it's ruleFromTo)") && p.Contains("valueMax"));
        }

        [Fact]
        public void Check_RefusesWhatIsntAnObject()
        {
            Assert.NotEmpty(TokenFileFormat.Check(JsonNode.Parse("[1, 2]")));
            Assert.NotEmpty(TokenFileFormat.Check(null));
        }

        [Fact]
        public void Check_ListsAtMostMaxProblems()
        {
            var token = Minimal();
            var parts = new JsonArray();
            for (var i = 0; i < 40; i++)
                parts.Add(new JsonObject { ["type"] = "rect" }); // each without its required name
            token["additions"] = parts;

            var problems = TokenFileFormat.Check(token);

            Assert.Equal(TokenFileFormat.MaxProblems + 1, problems.Count);
            Assert.StartsWith("... and", problems[^1]);
        }

        // The schema is a copy: the addon registry's is the source, and the token editor (frontend)
        // checks with another copy. Checked when those repositories sit next to this one.
        [Fact]
        public void Schema_IsTheAddonRegistrysOne()
        {
            var workspace = Path.GetDirectoryName(RepoRoot())!;
            foreach (var copy in new[]
            {
                Path.Combine(workspace, "NordvikManager-Addons", "schemas", "token.json"),
                Path.Combine(workspace, "NordvikManagerFrontEnd", "src", "tokenTool", "token.schema.json"),
            })
            {
                if (!File.Exists(copy))
                    continue;
                Assert.True(JsonNode.DeepEquals(JsonNode.Parse(File.ReadAllText(copy)), TokenFileFormat.Schema),
                    $"Services/Agents/TokenFiles/token.schema.json differs from {copy}: copy the registry's schema over it.");
            }
        }

        // JsonSchema.Net 9+ is under a fee EULA; 8.0.5 is the last MIT one (see the csproj).
        [Fact]
        public void SchemaLibrary_IsTheLastMitVersion()
        {
            var version = typeof(Json.Schema.JsonSchema).Assembly.GetName().Version!;

            Assert.True(version.Major < 9, $"JsonSchema.Net {version} isn't MIT: keep it at 8.0.5.");
        }
    }
}
