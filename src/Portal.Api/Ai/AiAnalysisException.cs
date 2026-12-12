namespace Portal.Api.Ai;

public sealed class AiAnalysisException : Exception
{
    public string UserMessage { get; }

    public AiAnalysisException(string userMessage, Exception? innerException = null)
        : base(userMessage, innerException)
    {
        UserMessage = userMessage;
    }
}
