namespace Game.Logic
{
    /// <summary>
    /// Registry for the type codes of the game's own <see cref="Metaplay.Core.Message.MetaRequest"/> and
    /// <see cref="Metaplay.Core.Message.MetaResponse"/> payloads. The SDK's own codes are below 100.
    /// </summary>
    public static class RequestCodes
    {
        // 100-109: the guest handover into an installed web app (SharedCode/Session/GuestHandoverMessages.cs).
        public const int GuestHandoverMintRequest  = 100;
        public const int GuestHandoverMintResponse = 101;
    }
}
