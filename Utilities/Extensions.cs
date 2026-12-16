using Discord;
using Discord.Net;
using Discord.WebSocket;
using DiscordVideoBot.Workers;

namespace DiscordVideoBot.Utilities;

public static class Extensions
{
    /// <summary>
    /// Sends a message only the requester sees.
    /// Goes through <paramref name="interaction"/> (default: the /download command) while its token is valid, ephemeral in guilds.
    /// Otherwise it goes to the user's DMs. When the user doesn't accept DMs from the bot, it replies in the request's channel instead.
    /// </summary>
    public static async Task ReplyPrivately(
        this IDiscordClient client,
        DownloadInfo request,
        string text,
        ILogger logger,
        MessageComponent? components = null,
        SocketInteraction? interaction = null)
    {
        if (await (interaction ?? request.Command).TryFollowup(i => i.FollowupAsync(text, components: components, ephemeral: !i.IsDMInteraction), logger))
            return;

        try
        {
            await client.SendDm(request, text, components);
            return;
        }
        catch (HttpException ex) when (!request.IsDm && ex.CannotDm())
        {
            logger.LogInformation("Can't DM user {UserId} ({Error}), replying in the channel instead", request.UserId, ex.Message);
        }

        var channel = await client.GetChannelAsync(request.ChannelId) as IMessageChannel ?? throw new Exception("Channel not found");
        // A /download request has no message to reply to, so tag the requester instead.
        if (request.ReplyId == 0) text = $"{MentionUtils.MentionUser(request.UserId)} {text}";
        await channel.SendMessageAsync(text,
            messageReference: request.ReplyId != 0 ? new MessageReference(request.ReplyId) : null,
            components: components);
    }

    // Replies to the request if it was made in DMs.
    public static async Task SendDm(this IDiscordClient client, DownloadInfo request, string text, MessageComponent? components = null)
    {
        var user = await client.GetUserAsync(request.UserId) ?? throw new Exception("User not found");
        var dmChannel = await user.CreateDMChannelAsync();
        await dmChannel.SendMessageAsync(text,
            messageReference: request.IsDm && request.ReplyId != 0 ? new MessageReference(request.ReplyId) : null,
            components: components);
    }

    // Users can turn off DMs from server members or block the bot.
    public static bool CannotDm(this HttpException ex) =>
        ex.DiscordCode is DiscordErrorCode.CannotSendMessageToUser or DiscordErrorCode.CannotSendMessagesToThisUserDueToHavingNoMutualGuilds;

    // Interaction tokens expire after 15 minutes. Returns false when the interaction can't be used, so the caller falls back.
    public static async Task<bool> TryFollowup(this SocketInteraction? interaction, Func<SocketInteraction, Task> followup, ILogger logger)
    {
        if (interaction is not { IsValidToken: true }) return false;

        try
        {
            await followup(interaction);
            return true;
        }
        // Only an expired token falls back.
        catch (HttpException ex) when (ex.DiscordCode is DiscordErrorCode.InvalidWebhookToken or DiscordErrorCode.UnknownWebhook)
        {
            logger.LogInformation("Interaction no longer usable ({Error}), falling back to a normal message", ex.Message);
            return false;
        }
    }
}
