// Please see documentation at https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// for details on configuring this project to bundle and minify static web assets.

// Write your JavaScript code.
// Toggle sidebar on mobile - with null check
const menuToggle = document.querySelector('.menu-toggle');
if (menuToggle) {
    menuToggle.addEventListener('click', function () {
        const sidebar = document.querySelector('.gmail-sidebar');
        if (sidebar) {
            sidebar.classList.toggle('active');
        }
    });
}

// Better email item handling with event delegation
document.querySelector('.email-list')?.addEventListener('click', function (e) {
    // Mark as read when clicked
    const emailItem = e.target.closest('.email-item');
    if (emailItem) {
        emailItem.classList.remove('unread');

        // You would typically also make an API call here to update the read status
        const emailId = emailItem.dataset.emailId;
        // markAsRead(emailId); // Your API call function
    }

    // Handle star toggle
    const starIcon = e.target.closest('.star-toggle');
    if (starIcon) {
        e.stopPropagation(); // Prevent marking as read when clicking star
        const emailId = starIcon.dataset.emailId;
        const isStarred = starIcon.dataset.isStarred === 'true';

        // Toggle visual state immediately
        starIcon.classList.toggle('bi-star');
        starIcon.classList.toggle('bi-star-fill');
        starIcon.classList.toggle('text-warning');
        starIcon.classList.toggle('text-muted');

        // Update dataset
        starIcon.dataset.isStarred = (!isStarred).toString();

        // You would typically make an API call here
        // toggleStar(emailId, !isStarred); // Your API call function
    }

    // Handle checkbox clicks (prevent event bubbling)
    if (e.target.classList.contains('email-checkbox') ||
        e.target.classList.contains('form-check-input')) {
        e.stopPropagation();
    }
});

// Select all checkbox functionality
document.querySelector('#select-all')?.addEventListener('change', function (e) {
    const checkboxes = document.querySelectorAll('.email-checkbox');
    checkboxes.forEach(checkbox => {
        checkbox.checked = e.target.checked;
    });
});

document.addEventListener('DOMContentLoaded', function () {
    // Handle logout form submission
    const logoutForm = document.getElementById('logoutForm');
    if (logoutForm) {
        logoutForm.addEventListener('submit', function (e) {
            // No need for preventDefault or manual submit
            // Let the form submit normally
        });
    }
});