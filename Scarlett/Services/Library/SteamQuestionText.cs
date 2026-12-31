namespace Scarlett.Services.Library
{
    /// <summary>
    /// What the loading screen's card says about each question of Steam's (<see cref="SteamQuestion"/>), as the keys of its
    /// texts: {0} is the game. They say what Steam's own window says about it, in Scarlett's words. No WinUI here.
    /// </summary>
    internal static class SteamQuestionText
    {
        /// <summary>The line under a question that needs no more explaining: it is answered in Steam.</summary>
        public const string AnswerInSteam = "SteamWaitsForYourAnswer";

        public static (string Title, string Text) Of(SteamQuestion question) => question switch
        {
            SteamQuestion.License => ("0HasALicenseToAccept", AnswerInSteam),
            SteamQuestion.Version => ("WhichVersionDoYouWantToPlay", AnswerInSteam),
            SteamQuestion.SavesDiffer => ("YourSavesOf0Differ", "YourSavesDifferSteamOverwritesOne"),
            SteamQuestion.SavesNotSynced => ("SteamCouldntSyncYourSavesOf0", "SavesNotSyncedMayLoseProgress"),
            SteamQuestion.SavesNotUploaded => ("YourLatestSaveOf0IsntInTheCloud", "SavesNotUploadedMayDiffer"),
            SteamQuestion.CloudSaves => ("SteamAsksAboutTheCloudSavesOf0", AnswerInSteam),
            SteamQuestion.LayoutsDiffer => ("YourControllerLayoutsDiffer", "YourLayoutsDifferSteamOverwritesOne"),
            SteamQuestion.OtherSession => ("YoureAlreadyPlayingOnAnotherPc", "OtherSessionEndsThere"),
            SteamQuestion.SetupFailed => ("TheSetupOf0Failed", "SetupFailedMayHaveProblems"),
            SteamQuestion.VrHeadset => ("SteamAsksAboutYourVrHeadset", AnswerInSteam),
            SteamQuestion.ProductKey => ("SteamShowsTheProductKeyOf0", "ProductKeyMayBeNeeded"),
            SteamQuestion.Parameters => ("SomethingStarts0WithParameters", "ParametersCancelIfNotYou"),
            SteamQuestion.Notice => ("0HasANoticeBeforeItStarts", AnswerInSteam),
            _ => ("SteamHasAQuestion", AnswerInSteam),
        };
    }
}
