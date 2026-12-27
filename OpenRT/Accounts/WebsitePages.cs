namespace OpenRT.Accounts
{
    /// <summary>The pages of the OpenRT website that the game opens in the player's browser.</summary>
    public static class WebsitePages
    {
        private const string Home = "https://openrt.xiph.me";

        /// <summary>Making an account, which needs an invitation.</summary>
        public const string Register = Home + "/invite";

        public const string ForgottenPassword = Home + "/forgot-password";
    }
}
