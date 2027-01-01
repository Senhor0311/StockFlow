using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace StockFlow.Pages;

[Authorize]
public sealed class IndexModel : PageModel
{
    public void OnGet() => Response.Headers.CacheControl = "no-store";
}
