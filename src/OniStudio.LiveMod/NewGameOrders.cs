using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Klei.CustomSettings;
using Newtonsoft.Json.Linq;

namespace OniStudio.Live;

internal static class NewGameOrders
{
    private static T Field<T>(object owner, string name) where T : class =>
        AccessTools.Field(owner.GetType(), name)?.GetValue(owner) as T
        ?? throw new InvalidOperationException("Missing setup control " + name);

    private static void Click(KButton button)
    {
        string blocker = ScreenState.Obstruction(button);
        if (blocker != null) throw new InvalidOperationException("Button blocked by " + blocker);
        button.SignalClick(KKeyCode.Mouse0);
    }

    internal static object Execute(Game game, string name, JObject args)
    {
        if (name == "new_game")
        {
            if (game != null || MainMenu.Instance == null) throw new InvalidOperationException("Return to the main menu.");
            Click(Field<KButton>(MainMenu.Instance, "Button_NewGame"));
            return new { opened = true };
        }

        var modal = ScreenState.TopModal();
        int screen = modal == null ? 0 : modal.GetInstanceID();
        var choices = new Dictionary<string, System.Action>(StringComparer.Ordinal);
        object settings = null, crew = null;
        void Toggle(string id, MultiToggle control)
        {
            if (control != null && control.isActiveAndEnabled && control.onClick != null)
                choices.Add(id, () => control.onClick());
        }

        if (modal is ModeSelectScreen mode)
        {
            Toggle("survival", Field<MultiToggle>(mode, "survivalButton"));
            Toggle("no_sweat", Field<MultiToggle>(mode, "nosweatButton"));
        }
        else if (modal is ClusterCategorySelectionScreen category)
        {
            Toggle("classic", category.classicStyle?.button);
            Toggle("spaced_out", category.spacedOutStyle?.button);
            Toggle("vanilla", category.vanillaStyle?.button);
            Toggle("event", category.eventStyle?.button);
        }
        else if (modal is ColonyDestinationSelectScreen destination)
        {
            var map = Field<DestinationSelectPanel>(destination, "destinationMapPanel");
            var panel = Field<NewGameSettingsPanel>(destination, "newGameSettingsPanel");
            var current = panel.GetSetting(CustomGameSettingConfigs.ClusterLayout);
            settings = new
            {
                cluster = current, coordinate = CustomGameSettings.Instance.GetSettingsCoordinate(),
                seed = panel.GetSetting(CustomGameSettingConfigs.WorldgenSeed),
                cloud = panel.GetSetting(CustomGameSettingConfigs.SaveToCloud)
            };
            foreach (string key in Field<List<string>>(map, "clusterKeys"))
                choices.Add(key, () => panel.SetSetting(CustomGameSettingConfigs.ClusterLayout, key));
            if (Field<KButton>(destination, "shuffleButton").isInteractable)
                choices.Add("shuffle", () => Click(Field<KButton>(destination, "shuffleButton")));
            if (SaveLoader.GetCloudSavesAvailable())
            {
                choices.Add("local", () => panel.SetSetting(CustomGameSettingConfigs.SaveToCloud, "Disabled"));
                choices.Add("cloud", () => panel.SetSetting(CustomGameSettingConfigs.SaveToCloud, "Enabled"));
            }
            choices.Add("generate", () => Click(Field<KButton>(destination, "launchButton")));
        }
        else if (modal is WattsonMessage alert)
        {
            var start = Field<KButton>(alert, "button");
            if (start.isActiveAndEnabled && start.isInteractable) choices.Add("begin", () => Click(start));
        }
        else if (modal is MinionSelectScreen select)
        {
            var input = Field<KInputTextField>(select.GetComponent<BaseNaming>(), "inputField");
            if (name == "name_colony")
            {
                if (args.Value<int?>("screen") != screen) throw new ArgumentException("Crew selection changed.");
                string value = ColonyFiles.Label(args);
                input.text = value;
                input.onEndEdit.Invoke(input.text);
                if (input.text != value || !Field<KButton>(select, "proceedButton").isInteractable)
                    throw new InvalidOperationException("ONI rejected or changed the colony name. Check new_game_status.");
                return new { screen, name = input.text };
            }
            settings = new { name = input.text };
            var containers = Field<List<ITelepadDeliverableContainer>>(select, "containers").OfType<CharacterContainer>().ToArray();
            var stats = containers.Select(c => c.Stats).ToArray();
            crew = stats.Select((s, index) => new
            {
                index, name = s?.Name, traits = s?.Traits?.Where(t => t != null).Select(t => t.Id).ToArray(),
                interests = s?.skillAptitudes?.Keys.Select(g => g.Id).ToArray()
            }).ToArray();
            var embark = Field<KButton>(select, "proceedButton");
            for (int i = 0; i < containers.Length; i++)
            {
                var shuffle = Field<KButton>(containers[i], "reshuffleButton");
                if (shuffle.isActiveAndEnabled && shuffle.isInteractable)
                    choices.Add("reroll_" + i, () => Click(shuffle));
            }
            if (stats.Length > 0 && stats.All(s => s != null) && embark.isInteractable)
                choices.Add("embark", () => Click(embark));
        }
        var stage = modal == null ? (game == null ? "main_menu" : game.GameStarted() ? "colony" : "starting") : modal.GetType().Name;
        if (name == "name_colony") throw new InvalidOperationException("Choose a name on the starting crew screen.");
        if (name == "new_game_status") return new { stage, screen, settings, crew, choices = choices.Keys.ToArray() };
        string choice = args.Value<string>("choice");
        if (args.Value<int?>("screen") != screen || choice == null || !choices.TryGetValue(choice, out var run))
            throw new ArgumentException("Setup screen or option changed. Check new_game_status.");
        run();
        if (choice.StartsWith("reroll_", StringComparison.Ordinal))
        {
            try { return new { stage, screen, choice, accepted = true, after = Execute(game, "new_game_status", new JObject()) }; }
            catch (Exception ex) { return new { stage, screen, choice, accepted = true, readError = ex.GetBaseException().Message }; }
        }
        return new { stage, screen, choice, accepted = true };
    }
}
