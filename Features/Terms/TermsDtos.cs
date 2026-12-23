namespace Laneway.Api;

public record AcceptTermsDto(DateOnly? TermsVersion);

public record TermsNotAcceptedDto(DateOnly TermsVersion);
