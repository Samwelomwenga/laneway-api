using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Laneway.Api.Tests;

public class ExportRuleTests
{
    private static readonly Guid Me = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static readonly Guid[] Others = [.. Enumerable.Range(2, 6).Select(n => Guid.Parse(new string(char.Parse(n.ToString(CultureInfo.InvariantCulture)), 32)))];

    [Fact]
    public void The_user_is_You_and_everyone_else_a_member_label_that_holds_within_one_export()
    {
        var labels = new ExportLabels(Me, [.. Others, Me, Others[0]], new Random(1));

        Assert.Equal(ExportLabels.You, labels.For(Me));
        var named = Others.Select(labels.For).ToList();
        Assert.Equal(
            Enumerable.Range(1, Others.Length).Select(n => $"Member {n}").Order(StringComparer.Ordinal),
            named.Order(StringComparer.Ordinal));
        Assert.Equal(named, Others.Select(labels.For));
        Assert.Equal("Member 7", labels.For(Guid.NewGuid()));
    }

    [Fact]
    public void Two_exports_label_the_same_people_differently()
    {
        var first = new ExportLabels(Me, Others, new Random(1));
        var second = new ExportLabels(Me, Others, new Random(2));

        Assert.NotEqual(Others.Select(first.For), Others.Select(second.For));
    }

    [Fact]
    public void Activity_data_names_people_by_label_and_keeps_everything_else()
    {
        var labels = new ExportLabels(Me, [Others[0]], new Random(1));
        using var data = JsonDocument.Parse($$"""
            {
              "actor": { "id": "{{Me}}", "username": "ana", "firstName": "Ana", "lastName": "Waweru" },
              "member": { "id": "{{Others[0]}}", "username": "ben", "firstName": "Ben", "lastName": "Otieno" },
              "board": { "id": "{{Others[1]}}", "name": "Roadmap" },
              "old": { "name": { "was": "Ana's plan" } }
            }
            """);

        var relabeled = labels.Relabel(data.RootElement)!;

        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse($$"""
                {
                  "actor": "You",
                  "member": "Member 1",
                  "board": { "id": "{{Others[1]}}", "name": "Roadmap" },
                  "old": { "name": { "was": "Ana's plan" } }
                }
                """),
            relabeled));
    }

    [Theory]
    [InlineData("jane.doe@example.org", "j***@example.org")]
    [InlineData("j@example.org", "j***@example.org")]
    [InlineData("@example.org", "***@example.org")]
    public void An_invitees_address_is_masked_to_its_first_letter_and_domain(string email, string masked) =>
        Assert.Equal(masked, ExportNames.Masked(email));

    [Theory]
    [InlineData("plan.txt", "plan.txt")]
    [InlineData("../../etc/passwd", "....etcpasswd")]
    [InlineData("C:\\temp\\a?b*.png", "Ctempab.png")]
    [InlineData("tab\there.txt", "tabhere.txt")]
    public void An_uploads_path_keeps_its_name_without_path_characters(string name, string kept)
    {
        var id = Guid.NewGuid();

        Assert.Equal($"files/{id}-{kept}", ExportNames.FilePath(id, name));
    }

    [Fact]
    public void The_readme_notes_every_field_of_every_file_and_nothing_else()
    {
        foreach (var file in ExportLayout.Files)
        {
            Assert.Equal(
                FieldsOf(file.Item, prefix: string.Empty).Order(StringComparer.Ordinal),
                file.Fields.Keys.Order(StringComparer.Ordinal));
        }

        var readme = ExportReadme.Write("ana", DateTime.UnixEpoch, [], []);
        Assert.All(
            ExportLayout.Files.SelectMany(file => file.Fields.Select(field => $"  {field.Key}: {field.Value}\n")),
            line => Assert.Contains(line, readme, StringComparison.Ordinal));
    }

    [Fact]
    public void The_about_your_data_text_carries_the_current_privacy_policy_date()
    {
        Assert.Contains(
            $"privacy policy dated {LegalVersions.PrivacyPolicy:yyyy-MM-dd}.",
            ExportReadme.AboutYourData,
            StringComparison.Ordinal);
        Assert.Contains(ExportReadme.AboutYourData.Trim(), ExportReadme.Write("ana", DateTime.UnixEpoch, [], []), StringComparison.Ordinal);
    }

    private static IEnumerable<string> FieldsOf(Type type, string prefix)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var name = prefix + JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            yield return name;
            if (property.PropertyType.IsGenericType
                && property.PropertyType.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)
                && property.PropertyType.GetGenericArguments()[0] is { IsClass: true } item
                && item != typeof(string))
            {
                foreach (var nested in FieldsOf(item, name + "."))
                {
                    yield return nested;
                }
            }
        }
    }
}
