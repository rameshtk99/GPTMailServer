using Microsoft.AspNetCore.Mvc;
using GPTMailServer.Models.ViewModel;
using Microsoft.AspNetCore.Http; // Add this namespace
using System.Security.Claims;

namespace GPTMailServer.Components
{
    public class ComposeViewComponent : ViewComponent
    {
        private readonly IHttpContextAccessor _httpContextAccessor;

        public ComposeViewComponent(IHttpContextAccessor httpContextAccessor)
        {
            _httpContextAccessor = httpContextAccessor;
        }

        public IViewComponentResult Invoke()
        {
            var user = _httpContextAccessor.HttpContext.User;
            var model = new ComposeViewModel
            {
                Sender = user.FindFirstValue(ClaimTypes.Email),
                SenderName = user.Identity?.Name
            };

            return View(model);
        }
    }
}