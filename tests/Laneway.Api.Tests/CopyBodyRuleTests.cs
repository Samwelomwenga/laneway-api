using FluentValidation.Results;
using Xunit;

namespace Laneway.Api.Tests;

public class CopyBodyRuleTests
{
    [Theory]
    [InlineData("board", "WorkspaceId")]
    [InlineData("list", "BoardId")]
    [InlineData("card", "ListId")]
    public void A_copy_needs_its_destination(string copy, string field)
    {
        var failure = Assert.Single(Validate(copy, destination: null, name: null));

        Assert.Equal((field, ErrorCodes.Required), (failure.PropertyName, failure.ErrorCode));
    }

    [Theory]
    [InlineData("board", FieldLimits.BoardName, "Name")]
    [InlineData("list", FieldLimits.ListName, "Name")]
    [InlineData("card", FieldLimits.CardTitle, "Title")]
    public void A_name_past_its_limit_is_tooLong(string copy, int limit, string field)
    {
        Assert.Empty(Validate(copy, Guid.NewGuid(), new string('x', limit)));

        var failure = Assert.Single(Validate(copy, Guid.NewGuid(), new string('x', limit + 1)));

        Assert.Equal((field, ErrorCodes.TooLong), (failure.PropertyName, failure.ErrorCode));
    }

    [Theory]
    [InlineData(typeof(CopyPart))]
    [InlineData(typeof(BoardCopyPart))]
    public void Comments_are_not_a_keep_value(Type parts)
    {
        Assert.DoesNotContain("Comments", Enum.GetNames(parts));
    }

    [Fact]
    public void Checklists_or_attachments_without_cards_is_requiresCards_on_that_entry()
    {
        var errors = ValidateBoard(keep: [BoardCopyPart.Labels, BoardCopyPart.Checklists, BoardCopyPart.Attachments]);

        Assert.Equal(["Keep[1]", "Keep[2]"], errors.ConvertAll(error => error.PropertyName));
        Assert.All(errors, error => Assert.Equal(ErrorCodes.RequiresCards, error.ErrorCode));
    }

    [Fact]
    public void Checklists_and_attachments_are_fine_alongside_cards()
    {
        Assert.Empty(ValidateBoard(keep: [BoardCopyPart.Checklists, BoardCopyPart.Attachments, BoardCopyPart.Cards]));
    }

    [Fact]
    public void A_requiresCards_entry_comes_back_with_the_other_body_errors()
    {
        var errors = ValidateBoard(
            keep: [BoardCopyPart.Checklists], name: new string('x', FieldLimits.BoardName + 1));

        Assert.Equal(
            [("Name", ErrorCodes.TooLong), ("Keep[0]", ErrorCodes.RequiresCards)],
            errors.ConvertAll(error => (error.PropertyName, error.ErrorCode)));
    }

    private static List<ValidationFailure> Validate(string copy, Guid? destination, string? name) => copy switch
    {
        "board" => new CopyBoardDtoValidator().Validate(new CopyBoardDto(destination, name)).Errors,
        "list" => new CopyListDtoValidator().Validate(new CopyListDto(destination, name)).Errors,
        _ => new CopyCardDtoValidator().Validate(new CopyCardDto(destination, name)).Errors
    };

    private static List<ValidationFailure> ValidateBoard(List<BoardCopyPart> keep, string? name = null) =>
        new CopyBoardDtoValidator().Validate(new CopyBoardDto(Guid.NewGuid(), name, keep)).Errors;
}
