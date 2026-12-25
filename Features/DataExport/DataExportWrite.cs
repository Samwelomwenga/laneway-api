namespace Laneway.Api;

public record DataExportDto
(
    string? Password
)
{
    public string? Password { get; init; } = Passwords.Normalize(Password);
}

public sealed record DataExportWrite(string Password)
{
    public static DataExportWrite Of(DataExportDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);

        return new DataExportWrite(Writes.Required(dto.Password, "password"));
    }
}
