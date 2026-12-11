using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaskMap.Web.Data.Entities;

namespace TaskMap.Web.Pages.Account;

public sealed class LogoutModel(SignInManager<AppUser> signInManager) : PageModel
{
    public IActionResult OnGet()
    {
        Response.Headers.Allow = "POST";
        return StatusCode(StatusCodes.Status405MethodNotAllowed);
    }

    public async Task<IActionResult> OnPostAsync()
    {
        await signInManager.SignOutAsync();

        if (Request.IsHttps)
        {
            Response.Headers["Clear-Site-Data"] = "\"cookies\", \"storage\", \"cache\"";
        }

        TempData["StatusMessage"] = "Вы вышли из учётной записи.";
        return RedirectToPage("/Index");
    }
}
