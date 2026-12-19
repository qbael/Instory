using Instory.API.DTOs;

public class NewsFeedItemDTO
{
    public required string FeedType { get; set; }
    public DateTime FeedCreatedAt { get; set; }

    public int? ShareId { get; set; }
    public string? ShareCaption { get; set; }
    public UserDTO? Sharer { get; set; }

    public required PostResponseDTO Post { get; set; }
}