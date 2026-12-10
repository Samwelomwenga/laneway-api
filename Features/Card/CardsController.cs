using Microsoft.AspNetCore.Mvc;

namespace Laneway.Api;

[ApiController]
[Route("api/v1/[controller]")]
public class CardsController : ApiControllerBase
{
    private readonly ICardService _cardService;
    private readonly ICardCopyService _cardCopyService;

    public CardsController(ICardService cardService, ICardCopyService cardCopyService)
    {
        _cardService = cardService;
        _cardCopyService = cardCopyService;
    }

    [HttpGet("/api/v1/lists/{listId}/cards")]
    public async Task<ActionResult<PagedResponse<CardDto>>> GetCards(
        Guid listId, [FromQuery] CardSearchDto searchDto)
    {
        var response = await _cardService.GetAllAsync(listId, searchDto);
        return ToActionResult(response);
    }

    [HttpGet("/api/v1/boards/{boardId}/cards")]
    public async Task<ActionResult<PagedResponse<CardDto>>> GetArchivedBoardCards(
        Guid boardId, [FromQuery] BoardCardSearchDto searchDto)
    {
        var response = await _cardService.GetArchivedOnBoardAsync(boardId, searchDto);
        return ToActionResult(response);
    }

    [HttpGet("{id}")]
    [NoQuery]
    public async Task<ActionResult<ApiResponse<CardViewDto>>> GetCard(Guid id)
    {
        var response = await _cardService.GetByIdAsync(id);
        return ToActionResult(response);
    }

    [HttpPost("/api/v1/lists/{listId}/cards")]
    public async Task<ActionResult<ApiResponse<CardDto>>> CreateCard(
        Guid listId, [FromBody] CreateCardDto createCardDto)
    {
        var response = await _cardService.CreateAsync(CreateCardWrite.Of(listId, createCardDto));
        if (!response.Success)
        {
            return ToActionResult(response);
        }
        return CreatedAtAction(nameof(GetCard), new { id = response.Data!.Id }, response);
    }

    [HttpPost("{id}/copies")]
    public async Task<ActionResult<ApiResponse<CardDto>>> CopyCard(Guid id, [FromBody] CopyCardDto copyCardDto)
    {
        var response = await _cardCopyService.CopyAsync(id, CopyCardWrite.Of(copyCardDto));
        if (!response.Success)
        {
            return ToActionResult(response);
        }
        return CreatedAtAction(nameof(GetCard), new { id = response.Data!.Id }, response);
    }

    [HttpPut("{id}")]
    public async Task<ActionResult<ApiResponse<CardDto>>> UpdateCard(Guid id, [FromBody] UpdateCardDto updateCardDto)
    {
        var response = await _cardService.UpdateAsync(id, UpdateCardWrite.Of(updateCardDto));
        return ToActionResult(response);
    }

    [HttpPut("{id}/position")]
    public async Task<ActionResult<ApiResponse<CardDto>>> MoveCard(Guid id, [FromBody] MoveCardDto moveCardDto)
    {
        var response = await _cardService.MoveAsync(id, MoveCardWrite.Of(moveCardDto));
        return ToActionResult(response);
    }

    [HttpPost("{cardId}/labels/{labelId}")]
    public async Task<ActionResult<ApiResponse<bool>>> AddCardLabel(Guid cardId, Guid labelId)
    {
        var response = await _cardService.AddLabelAsync(cardId, labelId);
        return ToActionResult(response);
    }

    [HttpDelete("{cardId}/labels/{labelId}")]
    public async Task<ActionResult<ApiResponse<bool>>> RemoveCardLabel(Guid cardId, Guid labelId)
    {
        var response = await _cardService.RemoveLabelAsync(cardId, labelId);
        return ToActionResult(response);
    }

    [HttpPut("{id}/cover")]
    public async Task<ActionResult<ApiResponse<bool>>> SetCardCover(Guid id, [FromBody] CoverDto coverDto)
    {
        var response = await _cardService.SetCoverAsync(id, coverDto);
        return ToActionResult(response);
    }

    [HttpPut("{id}/archived")]
    public async Task<ActionResult<ApiResponse<bool>>> SetCardArchived(Guid id, [FromBody] ArchivedDto archivedDto)
    {
        var response = await _cardService.SetArchivedAsync(id, ArchivedWrite.Of(archivedDto));
        return ToActionResult(response);
    }

    [HttpDelete("{id}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteCard(Guid id)
    {
        var response = await _cardService.DeleteAsync(id);
        return ToActionResult(response);
    }

}
