using System;
using System.Collections.Generic;
using Oxide.Core.Plugins;
using Oxide.Core.Configuration;
using Oxide.Core.Libraries.Covalence;

namespace Oxide.Plugins
{
    [Info("NoSteamBlocker", "AliGhasab", "1.0.0")]
    [Description("Blocks or flags players who don't authenticate with Steam (no-steam/cracked clients). Configurable whitelist and messages.")]
    public class NoSteamBlocker : RustPlugin
    {
        // config structure
        private class PluginConfig
        {
            public bool Enabled { get; set; } = true;
            public bool KickNoSteam { get; set; } = true; // if false, will allow but send message + log
            public string KickMessage { get; set; } = "[Server] ورود تنها برای کاربران Steam مجاز است. لطفاً بازی را از Steam خریداری کنید.";
            public string WarnMessage { get; set; } = "[Server] شما به‌عنوان بازیکن بدون Steam شناسایی شده‌اید.";
            public List<ulong> Whitelist { get; set; } = new List<ulong>();
            public bool AllowAdmins { get; set; } = true; // don't block admins/owner
            public bool LogToConsole { get; set; } = true;
        }

        private PluginConfig config;

        #region Oxide Hooks

        void OnServerInitialized()
        {
            LoadConfigData();
            Puts("NoSteamBlocker loaded. Enabled: " + config.Enabled);
        }

        protected override void LoadDefaultConfig()
        {
            PrintWarning("Creating a new config file for NoSteamBlocker");
            config = new PluginConfig();
            SaveConfigData();
        }

        private void LoadConfigData()
        {
            try
            {
                config = Config.ReadObject<PluginConfig>();
                if (config == null) throw new Exception("config was null");
            }
            catch (Exception ex)
            {
                PrintError("Failed loading config, generating defaults: " + ex.Message);
                LoadDefaultConfig();
            }
        }

        private void SaveConfigData()
        {
            Config.WriteObject(config, true);
        }

        // OnUserApprove runs when the server is approving a connection (pre-join). Returning a non-null string will deny connection and send that as the reason.
        object OnUserApprove(Network.Connection connection)
        {
            if (!config.Enabled) return null;

            try
            {
                // connection.userid is usually the player's SteamID64 (ulong). For no-steam/cracked clients this may be 0.
                var steamId = connection.userid; // type: ulong

                if (config.AllowAdmins)
                {
                    // If this connection will become an admin/owner we should allow. We can't reliably determine permissions here, but allow if ownerid matches.
                    // NOTE: ownerid is configured in server.cfg and is available via ConVar.Server.ownerid? We'll do a simple check against cfg ownerid list.
                    // If ownerid set and matches steamid, allow.
                    var ownerId = ConVar.Server.GetString("ownerid");
                    if (!string.IsNullOrEmpty(ownerId))
                    {
                        var ownerParts = ownerId.Split(' ');
                        foreach (var part in ownerParts)
                        {
                            if (ulong.TryParse(part, out var oid) && oid == steamId && steamId != 0UL)
                                return null; // allow owner
                        }
                    }
                }

                // whitelist check
                if (steamId != 0UL && config.Whitelist.Contains(steamId))
                    return null;

                // if steamId == 0 then this is almost certainly a no-steam/cracked client
                if (steamId == 0UL)
                {
                    if (config.LogToConsole) Puts($"Blocking no-steam connection from '{connection.username}' (ip: {connection.ipaddress})");

                    if (config.KickNoSteam)
                    {
                        // returning a string from OnUserApprove denies the connection with that reason
                        return config.KickMessage;
                    }
                    else
                    {
                        // allow but send a warning message after they join using a queued message. We can't send messages here, so mark by storing and let OnPlayerInit handle it.
                        PendingWarns[connection.userid] = connection.username;
                        return null;
                    }
                }
            }
            catch (Exception ex)
            {
                PrintError("Error in OnUserApprove: " + ex.Message);
            }

            return null;
        }

        // When player has initialized in the world
        private Dictionary<ulong, string> PendingWarns = new Dictionary<ulong, string>();

        void OnPlayerInit(BasePlayer player)
        {
            if (!config.Enabled) return;

            try
            {
                if (PendingWarns.TryGetValue(player.userID, out var name))
                {
                    // send chat message
                    player.ChatMessage(config.WarnMessage);
                    PendingWarns.Remove(player.userID);

                    if (config.LogToConsole) Puts($"Warned no-steam player {name} ({player.userID})");
                }
            }
            catch (Exception ex)
            {
                PrintError("Error in OnPlayerInit: " + ex.Message);
            }
        }

        #endregion

        #region Commands

        [ConsoleCommand("nosteam.reload")]
        private void cmdReload(ConsoleSystem.Arg arg)
        {
            LoadConfigData();
            SendReply(arg, "NoSteamBlocker: config reloaded.");
        }

        [ChatCommand("nosteam")] // /nosteam help
        private void cmdChatHelp(BasePlayer player, string command, string[] args)
        {
            if (args.Length == 0)
            {
                player.ChatMessage("NoSteamBlocker v1.0 commands:\n/nosteam allow <steamid64> - add to whitelist\n/nosteam remove <steamid64> - remove from whitelist\n/nosteam list - show whitelist\n/nosteam reload - reload config\n/nosteam toggle - enable/disable plugin (admin only)");
                return;
            }

            if (!player.IsAdmin)
            {
                player.ChatMessage("فقط ادمین‌ها می‌توانند از این دستورات استفاده کنند.");
                return;
            }

            switch (args[0].ToLower())
            {
                case "allow":
                    if (args.Length < 2 || !ulong.TryParse(args[1], out var addId))
                    {
                        player.ChatMessage("Usage: /nosteam allow <steamid64>");
                        return;
                    }
                    if (!config.Whitelist.Contains(addId)) config.Whitelist.Add(addId);
                    SaveConfigData();
                    player.ChatMessage("Added to whitelist: " + addId);
                    break;
                case "remove":
                    if (args.Length < 2 || !ulong.TryParse(args[1], out var remId))
                    {
                        player.ChatMessage("Usage: /nosteam remove <steamid64>");
                        return;
                    }
                    if (config.Whitelist.Contains(remId)) config.Whitelist.Remove(remId);
                    SaveConfigData();
                    player.ChatMessage("Removed from whitelist: " + remId);
                    break;
                case "list":
                    if (config.Whitelist.Count == 0) player.ChatMessage("Whitelist خالی است.");
                    else
                    {
                        player.ChatMessage("Whitelist:");
                        foreach (var id in config.Whitelist) player.ChatMessage(id.ToString());
                    }
                    break;
                case "reload":
                    LoadConfigData();
                    player.ChatMessage("Config reloaded.");
                    break;
                case "toggle":
                    config.Enabled = !config.Enabled;
                    SaveConfigData();
                    player.ChatMessage("NoSteamBlocker enabled: " + config.Enabled);
                    break;
                default:
                    player.ChatMessage("Unknown subcommand.");
                    break;
            }
        }

        #endregion

        #region Helpers
        // Small helper to send a reply to console or player
        private void SendReply(ConsoleSystem.Arg arg, string msg)
        {
            if (arg.Connection != null && arg.Connection.player != null)
                arg.ReplyWith(msg);
            else
                Puts(msg);
        }
        #endregion
    }
}
