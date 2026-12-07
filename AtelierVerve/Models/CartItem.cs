namespace AtelierVerve.Models;

public class CartItem
{
    public int Id { get; set; }
    public string CartKey { get; set; } = string.Empty;
    public int ProductId { get; set; }
    public Product? Product { get; set; }
    public string SelectedSize { get; set; } = "M";
    public int Quantity { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
