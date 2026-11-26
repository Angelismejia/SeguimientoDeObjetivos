using System.ComponentModel.DataAnnotations;

namespace Application.DTOs.Users
{
    public class TimeZoneDto
    {
        // Lo manda el navegador (Intl.DateTimeFormat().resolvedOptions().timeZone).
        // El id IANA mas largo que existe ronda los 30 caracteres.
        [Required]
        [MaxLength(64)]
        public string TimeZone { get; set; } = string.Empty;
    }
}
