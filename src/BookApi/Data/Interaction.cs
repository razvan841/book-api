namespace BookApi.Data;

public class Interaction
{
    public const string Like = "like";
    public const string Dislike = "dislike";
    public const string ToRead = "to-read";
    public const string Favorite = "favorite";

    public Guid UserId { get; set; }

    public int BookId { get; set; }

    public required string Type { get; set; }

    public DateTime CreatedAt { get; set; }
}
