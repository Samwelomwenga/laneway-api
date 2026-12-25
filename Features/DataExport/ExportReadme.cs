using System.Globalization;
using System.Text;

namespace Laneway.Api;

public static class ExportReadme
{
    public const string AboutResourceName = "Laneway.Api.AboutYourData.txt";

    private static readonly Lazy<string> About = new(LoadAbout);

    public static string AboutYourData => About.Value;

    public static string Write(
        string username,
        DateTime exportedAt,
        IReadOnlyList<ExportManifestFile> counts,
        IReadOnlyList<(Guid Id, string Name)> missing)
    {
        ArgumentNullException.ThrowIfNull(counts);
        ArgumentNullException.ThrowIfNull(missing);

        var text = new StringBuilder();
        text.AppendLine("YOUR LANEWAY DATA");
        text.AppendLine("=================");
        text.AppendLine();
        text.AppendLine(CultureInfo.InvariantCulture, $"Everything Laneway holds about {username}, exported at {exportedAt:yyyy-MM-ddTHH:mm:ssZ}.");
        text.AppendLine();
        foreach (var file in counts)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  {file.Path}: {file.Count}");
        }

        if (missing.Count > 0)
        {
            text.AppendLine();
            text.AppendLine("Laneway could not read these files, so they are not in this download:");
            foreach (var (id, name) in missing)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  {id} {name}");
            }
        }

        text.AppendLine();
        text.AppendLine(AboutYourData.TrimEnd());
        text.AppendLine();
        text.AppendLine("THE FILES");
        text.AppendLine("=========");
        text.AppendLine();
        text.AppendLine("Every file is JSON in UTF-8. Times are UTC. You are \"You\". Other people are \"Member 1\",");
        text.AppendLine("\"Member 2\", and so on, the same in every file of this download and different in the next.");
        text.AppendLine("Ids of workspaces, boards, lists, cards, comments, and attachments stay, so files can point at");
        text.AppendLine("each other. Each file is a list, and an empty one is [].");
        text.AppendLine();
        text.AppendLine("manifest.json");
        text.AppendLine("  formatVersion: the layout's version. It goes up when a file or field is renamed or removed");
        text.AppendLine("  exportedAt: when this download was made");
        text.AppendLine("  privacyPolicyVersion: the date of the privacy policy the text above comes from");
        text.AppendLine("  files: each file and how many items it holds");
        text.AppendLine();
        text.AppendLine("files/");
        text.AppendLine("  The files you uploaded, named by attachment id and file name. Only there if you uploaded one.");
        foreach (var file in ExportLayout.Files)
        {
            text.AppendLine();
            text.AppendLine(file.Path);
            text.AppendLine(CultureInfo.InvariantCulture, $"  {file.About}");
            foreach (var (field, note) in file.Fields)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  {field}: {note}");
            }
        }

        return text.ToString().ReplaceLineEndings("\n");
    }

    private static string LoadAbout()
    {
        using var stream = typeof(ExportReadme).Assembly.GetManifestResourceStream(AboutResourceName)
            ?? throw new InvalidOperationException($"The embedded resource {AboutResourceName} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
