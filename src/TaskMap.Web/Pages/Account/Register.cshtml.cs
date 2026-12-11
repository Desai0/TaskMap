using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using TaskMap.Web.Data.Entities;
using TaskMap.Web.Security;

namespace TaskMap.Web.Pages.Account;

public sealed class RegisterModel(
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager) : PageModel
{
    [BindProperty]
    public InputModel Input { get; set; } = new();

    public string? ReturnUrl { get; private set; }

    public IActionResult OnGet(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return RedirectToPage("/Index");
        }

        ReturnUrl = returnUrl;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl = null)
    {
        ReturnUrl = returnUrl;
        if (!ModelState.IsValid)
        {
            return Page();
        }

        var email = Input.Email.Trim();
        var user = new AppUser
        {
            UserName = email,
            Email = email,
            FullName = Input.FullName.Trim(),
            JobTitle = string.IsNullOrWhiteSpace(Input.JobTitle) ? null : Input.JobTitle.Trim(),
            AvatarToken = "blue",
            CreatedAt = DateTime.UtcNow
        };

        var createResult = await userManager.CreateAsync(user, Input.Password);
        if (!createResult.Succeeded)
        {
            foreach (var error in createResult.Errors)
            {
                ModelState.AddModelError(string.Empty, TranslateIdentityError(error));
            }

            return Page();
        }

        await userManager.AddToRoleAsync(user, Roles.User);
        await signInManager.SignInAsync(user, isPersistent: false);

        TempData["StatusMessage"] = $"Добро пожаловать в TaskMap, {user.FullName}!";

        if (!string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl))
        {
            return LocalRedirect(returnUrl);
        }

        return RedirectToPage("/Index");
    }

    private static string TranslateIdentityError(IdentityError error) => error.Code switch
    {
        "DuplicateUserName" or "DuplicateEmail" => "Пользователь с таким адресом электронной почты уже зарегистрирован.",
        "PasswordTooShort" => "Пароль должен содержать не менее 6 символов.",
        "PasswordRequiresDigit" => "Пароль должен содержать хотя бы одну цифру.",
        "InvalidEmail" => "Укажите корректный адрес электронной почты.",
        _ => error.Description
    };

    public sealed class InputModel
    {
        [Required(ErrorMessage = "Укажите ваше имя и фамилию.")]
        [StringLength(120, MinimumLength = 2, ErrorMessage = "Имя должно быть от 2 до 120 символов.")]
        [Display(Name = "Имя и фамилия")]
        public string FullName { get; set; } = string.Empty;

        [StringLength(80, ErrorMessage = "Должность не может превышать 80 символов.")]
        [Display(Name = "Роль в команде / должность")]
        public string? JobTitle { get; set; }

        [Required(ErrorMessage = "Укажите адрес электронной почты.")]
        [EmailAddress(ErrorMessage = "Введите корректный адрес электронной почты.")]
        [Display(Name = "Электронная почта")]
        public string Email { get; set; } = string.Empty;

        [Required(ErrorMessage = "Введите пароль.")]
        [StringLength(100, MinimumLength = 6, ErrorMessage = "Пароль должен содержать не менее 6 символов.")]
        [DataType(DataType.Password)]
        [Display(Name = "Пароль")]
        public string Password { get; set; } = string.Empty;

        [Required(ErrorMessage = "Подтвердите пароль.")]
        [DataType(DataType.Password)]
        [Compare(nameof(Password), ErrorMessage = "Пароли не совпадают.")]
        [Display(Name = "Подтверждение пароля")]
        public string ConfirmPassword { get; set; } = string.Empty;
    }
}
