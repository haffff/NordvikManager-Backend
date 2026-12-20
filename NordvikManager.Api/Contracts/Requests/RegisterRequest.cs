namespace NordvikManager.Models
{
    /// <summary>
    /// A registration to pass on to Central, which checks every field and says what is wrong.
    /// All nullable: ASP.NET Core refuses a body without a non-nullable field on its own, with
    /// an answer the form can't show, and the email and (on an open server) the invite code
    /// may be left out.
    /// </summary>
    public class RegisterRequest
    {
        public string? Email { get; set; }
        public string? Password { get; set; }
        public string? Username { get; set; }
        public string? InviteCode { get; set; }
        /// <summary>The answer to Central's signup puzzle (ALTCHA), passed on as it came.</summary>
        public string? Altcha { get; set; }
        /// <summary>Central's hidden honeypot field: a person leaves it empty. Passed on as it came.</summary>
        public string? NmTrapField { get; set; }
    }
}
