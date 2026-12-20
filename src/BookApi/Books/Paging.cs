using System.ComponentModel.DataAnnotations;

namespace BookApi.Books;

public static class Paging
{
    public const int DefaultSize = 20;
    public const int MaxSize = 100;

    public static int Pages(int total, int pageSize) => (total + pageSize - 1) / pageSize;
}

public class PageSizeAttribute : RangeAttribute
{
    public PageSizeAttribute() : base(1, Paging.MaxSize) => ErrorMessage = "You can show between {1} and {2} books per page.";
}
