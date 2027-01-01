using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace StockFlow.Pages;

[EnableRateLimiting("sign-in")]
public sealed class SignInModel(AccountService accounts, DemoAccounts demo) : PageModel
{
    [BindProperty] public string Username { get; set; } = "";
    [BindProperty] public string Password { get; set; } = "";
    public IEnumerable<DemoProfile> Shortcuts => demo.Profiles.Where(p => p.Available);

    public IActionResult OnGet() => User.Identity?.IsAuthenticated == true ? RedirectToPage("/Index") : Page();

    public async Task<IActionResult> OnPostAsync()
    {
        Response.Headers.CacheControl = "no-store";
        var principal = Username is { Length: > 0 and <= 80 } && Password is { Length: > 0 and <= 128 }
            ? await accounts.Authenticate(Username, Password) : null;
        if (principal is null)
        {
            ModelState.AddModelError("", "Sign-in failed. Check your passcode or ask the Director for help.");
            return Page();
        }
        await HttpContext.SignInAsync(principal);
        return RedirectToPage("/Index");
    }

    public async Task<IActionResult> OnPostLogoutAsync()
    {
        await accounts.Revoke(User);
        await HttpContext.SignOutAsync();
        return RedirectToPage("/SignIn");
    }
}
