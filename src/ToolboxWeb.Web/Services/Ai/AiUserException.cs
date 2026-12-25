namespace ToolboxWeb.Web.Services.Ai;

/// <summary>Something the person can fix; the message is ready to show.</summary>
public sealed class AiUserException(string message) : Exception(message);
