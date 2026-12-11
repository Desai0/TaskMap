using Microsoft.AspNetCore.Mvc.RazorPages;

namespace TaskMap.Web.Pages.Account;

public sealed class AccessDeniedModel : PageModel
{
    public void OnGet()
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
    }
}
