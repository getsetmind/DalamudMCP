using System.Text.Json;
using System.Text.Json.Serialization;
using DalamudMCP.Plugin.Configuration;
using DalamudMCP.Plugin.Hosting;
using Manifold;
using Manifold.Generated;

namespace DalamudMCP.Plugin.Tests;

public sealed class PluginOperationExposurePolicyTests
{
    public static TheoryData<string> UnsafeOperationIds => new()
    {
        "unsafe.invoke.plugin-ipc",
        "plugin.ipc",
        "plugin.reload",
        "plugin.lifecycle.control",
        "plugin.package.control",
        "game.screenshot",
        "events.configure",
        "command.slash",
        "plugin.data.subscribe",
        "plugin.data.poll",
        "plugin.data.unsubscribe"
    };

    [Theory]
    [MemberData(nameof(UnsafeOperationIds))]
    public void IsUnsafeOperation_marks_fork_integration_operations_as_unsafe(string operationId)
    {
        Assert.True(PluginOperationExposurePolicy.IsUnsafeOperation(operationId));
    }

    [Fact]
    public void Explicit_capability_deny_overrides_legacy_action_toggle()
    {
        PluginUiConfiguration configuration = new() { EnableActionOperations = true };
        configuration.CapabilityPolicies["game.action.execute"] = new CapabilityPolicyConfiguration
        {
            Access = CapabilityAccessMode.Deny,
        };
        OperationDescriptor operation = CreateDescriptor("game.action.execute");

        Assert.False(PluginOperationExposurePolicy.IsVisible(operation, configuration));
        Assert.False(PluginOperationExposurePolicy.Authorize(operation, configuration, null).IsAllowed);
    }

    [Fact]
    public void Action_allowlist_is_enforced_for_direct_dispatch_authorization()
    {
        PluginUiConfiguration configuration = new();
        configuration.CapabilityPolicies["game.action.execute"] = new CapabilityPolicyConfiguration
        {
            Access = CapabilityAccessMode.Allow,
            AllowedActionTypes = ["Action"],
            AllowedActionIds = [42],
        };
        OperationDescriptor operation = CreateDescriptor("game.action.execute");

        CapabilityAuthorizationDecision allowed = PluginOperationExposurePolicy.Authorize(
            operation,
            configuration,
            new TestActionRequest("Action", 42));
        CapabilityAuthorizationDecision denied = PluginOperationExposurePolicy.Authorize(
            operation,
            configuration,
            new TestActionRequest("Item", 43));
        CapabilityAuthorizationDecision missingType = PluginOperationExposurePolicy.Authorize(
            operation,
            configuration,
            new TestActionRequest(null, 42));

        Assert.True(allowed.IsAllowed);
        Assert.False(denied.IsAllowed);
        Assert.False(missingType.IsAllowed);
    }

    [Fact]
    public void Plugin_target_allowlist_is_enforced()
    {
        PluginUiConfiguration configuration = new();
        configuration.CapabilityPolicies["plugin.lifecycle"] = new CapabilityPolicyConfiguration
        {
            Access = CapabilityAccessMode.Allow,
            AllowedPluginNames = ["AllowedPlugin"],
        };
        OperationDescriptor operation = CreateDescriptor("plugin.lifecycle.control");

        Assert.True(PluginOperationExposurePolicy.Authorize(
            operation,
            configuration,
            new TestPluginRequest("AllowedPlugin", "reload")).IsAllowed);
        Assert.False(PluginOperationExposurePolicy.Authorize(
            operation,
            configuration,
            new TestPluginRequest("OtherPlugin", "reload")).IsAllowed);
    }

    [Fact]
    public void Target_allowlist_recognizes_legacy_game_object_parameter_names()
    {
        PluginUiConfiguration configuration = new();
        configuration.CapabilityPolicies["game.action.execute"] = new CapabilityPolicyConfiguration
        {
            Access = CapabilityAccessMode.Allow,
            AllowedTargetObjectIds = ["0x42"],
        };
        OperationDescriptor operation = CreateDescriptor("target.object");

        Assert.True(PluginOperationExposurePolicy.Authorize(
            operation,
            configuration,
            new TestTargetRequest("0x42")).IsAllowed);
        Assert.False(PluginOperationExposurePolicy.Authorize(
            operation,
            configuration,
            new TestTargetRequest("0x43")).IsAllowed);
    }

    [Fact]
    public void Confirm_capability_remains_visible_but_requires_confirmation()
    {
        PluginUiConfiguration configuration = new();
        configuration.CapabilityPolicies["command.execute"] = new CapabilityPolicyConfiguration
        {
            Access = CapabilityAccessMode.Confirm,
        };
        OperationDescriptor operation = CreateDescriptor("command.slash");

        CapabilityAuthorizationDecision decision = PluginOperationExposurePolicy.Authorize(operation, configuration, null);

        Assert.True(PluginOperationExposurePolicy.IsVisible(operation, configuration));
        Assert.True(decision.RequiresConfirmation);
        Assert.False(decision.IsAllowed);
    }

    [Fact]
    public void Confirm_capability_validates_target_constraints_before_queuing_approval()
    {
        PluginUiConfiguration configuration = new();
        configuration.CapabilityPolicies["plugin.lifecycle"] = new CapabilityPolicyConfiguration
        {
            Access = CapabilityAccessMode.Confirm,
            AllowedPluginNames = ["AllowedPlugin"],
            MaximumCallsPerMinute = 3,
        };
        OperationDescriptor operation = CreateDescriptor("plugin.lifecycle.control");

        CapabilityAuthorizationDecision allowedTarget = PluginOperationExposurePolicy.Authorize(
            operation,
            configuration,
            new TestPluginRequest("AllowedPlugin", "reload"));
        CapabilityAuthorizationDecision deniedTarget = PluginOperationExposurePolicy.Authorize(
            operation,
            configuration,
            new TestPluginRequest("OtherPlugin", "reload"));

        Assert.True(allowedTarget.RequiresConfirmation);
        Assert.Equal(3, allowedTarget.MaximumCallsPerMinute);
        Assert.False(deniedTarget.IsAllowed);
        Assert.False(deniedTarget.RequiresConfirmation);
        Assert.Contains("outside the allowed targets", deniedTarget.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Result_limit_and_rate_limit_are_enforced_by_capability_policy()
    {
        PluginUiConfiguration configuration = new();
        configuration.CapabilityPolicies["game.data.read"] = new CapabilityPolicyConfiguration
        {
            Access = CapabilityAccessMode.Allow,
            MaximumResultCount = 25,
            MaximumCallsPerMinute = 4,
        };
        OperationDescriptor operation = CreateDescriptor("game-data.search");

        CapabilityAuthorizationDecision allowed = PluginOperationExposurePolicy.Authorize(
            operation,
            configuration,
            new TestLimitRequest(25));
        CapabilityAuthorizationDecision denied = PluginOperationExposurePolicy.Authorize(
            operation,
            configuration,
            new TestLimitRequest(26));
        CapabilityAuthorizationDecision missing = PluginOperationExposurePolicy.Authorize(
            operation,
            configuration,
            new TestLimitRequest(null));

        Assert.True(allowed.IsAllowed);
        Assert.Equal(4, allowed.MaximumCallsPerMinute);
        Assert.False(denied.IsAllowed);
        Assert.Contains("maximum '25'", denied.Reason, StringComparison.Ordinal);
        Assert.False(missing.IsAllowed);
        Assert.Contains("explicit limit", missing.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Dynamic_sensitive_modes_use_separate_permission_scopes()
    {
        PluginUiConfiguration configuration = new() { EnableUnsafeOperations = true };
        configuration.CapabilityPolicies["screenshot.capture"] = new CapabilityPolicyConfiguration { Access = CapabilityAccessMode.Allow };
        configuration.CapabilityPolicies["screenshot.save"] = new CapabilityPolicyConfiguration { Access = CapabilityAccessMode.Deny };
        configuration.CapabilityPolicies["plugin.self.manage"] = new CapabilityPolicyConfiguration { Access = CapabilityAccessMode.Confirm };

        CapabilityAuthorizationDecision capture = PluginOperationExposurePolicy.Authorize(
            CreateDescriptor("game.screenshot"),
            configuration,
            new TestScreenshotRequest(false));
        CapabilityAuthorizationDecision save = PluginOperationExposurePolicy.Authorize(
            CreateDescriptor("game.screenshot"),
            configuration,
            new TestScreenshotRequest(true));
        CapabilityAuthorizationDecision selfManage = PluginOperationExposurePolicy.Authorize(
            CreateDescriptor("plugin.package.control"),
            configuration,
            new TestPackageRequest("DalamudMCP", "update", true));

        Assert.True(capture.IsAllowed);
        Assert.False(save.IsAllowed);
        Assert.Equal("screenshot.save", save.PermissionScope);
        Assert.True(selfManage.RequiresConfirmation);
        Assert.Equal("plugin.self.manage", selfManage.PermissionScope);
    }

    [Theory]
    [InlineData("addon.control", "ui.control", "ui.interact")]
    [InlineData("addon.event", "ui.native-click", "ui.interact")]
    [InlineData("target.object", "game.target", "game.action.execute")]
    [InlineData("interact.with.target", "game.interact", "game.action.execute")]
    [InlineData("navigation.start", "game.navigation", "game.action.execute")]
    [InlineData("navigation.stop", "game.navigation", "game.action.execute")]
    [InlineData("addon.select.menu-item", "ui.menu", "ui.interact")]
    public void Scoped_grant_does_not_unlock_arbitrary_actions(string id, string scope, string legacy)
    {
        var config = new PluginUiConfiguration();
        var op = CreateDescriptor(id);
        Assert.False(PluginOperationExposurePolicy.IsVisible(op, config));
        config.CapabilityPolicies[legacy] = new() { Access = CapabilityAccessMode.Confirm };
        Assert.True(PluginOperationExposurePolicy.Authorize(op, config, null).RequiresConfirmation);
        config.CapabilityPolicies[legacy].Access = CapabilityAccessMode.Deny;
        Assert.False(PluginOperationExposurePolicy.Authorize(op, config, null).IsAllowed);
        config.CapabilityPolicies[scope] = new() { Access = CapabilityAccessMode.Allow };
        Assert.True(PluginOperationExposurePolicy.Authorize(op, config, null).IsAllowed);
        foreach (string other in new[] { "addon.callback.values", "addon.input", "game.action.execute", "command.slash", "plugin.ipc" })
            Assert.False(PluginOperationExposurePolicy.IsVisible(CreateDescriptor(other), config));
    }

    [Fact]
    public void A_narrower_editor_preserves_the_inherited_limits_and_does_not_change_the_parent()
    {
        var configuration = new PluginUiConfiguration();
        configuration.CapabilityPolicies["game.action.execute"] = new()
        {
            Access = CapabilityAccessMode.Confirm,
            AllowedTargetObjectIds = ["0x42"],
            MaximumCallsPerMinute = 5
        };
        var child = PluginOperationExposurePolicy.FindPolicy(configuration, "game.target")!.CopyForOverride();
        configuration.CapabilityPolicies["game.target"] = child;
        child.Access = CapabilityAccessMode.Allow;
        Assert.Equal(5, child.MaximumCallsPerMinute);
        Assert.False(PluginOperationExposurePolicy.Authorize(CreateDescriptor("target.object"), configuration,
            new TestTargetRequest("0x43")).IsAllowed);
        child.AllowedTargetObjectIds[0] = "0x43";
        Assert.True(PluginOperationExposurePolicy.Authorize(CreateDescriptor("interact.with.target"), configuration,
            new TestTargetRequest("0x42")).RequiresConfirmation);
    }

    [Theory]
    [InlineData("mouseClick", true)]
    [InlineData("stageClick", true)]
    [InlineData("stageClickExtra", false)]
    [InlineData("mouseDown", true)]
    [InlineData("mouseUp", true)]
    [InlineData("systemMouseClick", false)]
    [InlineData(" systemMouseClick ", false)]
    [InlineData("inputReceived", false)]
    [InlineData("listItemClick", false)]
    public void Native_click_does_not_enable_other_events(string eventType, bool allowed)
    {
        var configuration = new PluginUiConfiguration();
        configuration.CapabilityPolicies["ui.native-click"] = new() { Access = CapabilityAccessMode.Allow };
        var request = new Operations.AddonEventOperation.Request { EventType = eventType };
        Assert.Equal(allowed, PluginOperationExposurePolicy.Authorize(CreateDescriptor("addon.event"), configuration, request).IsAllowed);
    }

    private static readonly JsonSerializerOptions ProfileOptions = new()
    {
        PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate
    };

    [Fact]
    public void Example_session_profile_exposes_only_the_documented_mutations()
    {
        string json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "local-session-profile.json"));
        var configuration = JsonSerializer.Deserialize<PluginUiConfiguration>(json, ProfileOptions)!;
        Assert.False(configuration.AutoStartHttpServerOnLoad);
        Assert.False(configuration.EnableActionOperations);
        Assert.False(configuration.EnableUnsafeOperations);

        string[] expected = [
            "interact_with_target", "navigation_start", "navigation_stop", "operate_addon_control",
            "select_addon_menu_item", "send_addon_event", "target_object"
        ];
        var operations = GeneratedOperationRegistry.Operations;
        string[] readOnly = PluginOperationExposurePolicy.GetExpectedMcpToolNames(operations, new PluginUiConfiguration());
        string[] actual = PluginOperationExposurePolicy.GetExpectedMcpToolNames(operations, configuration);
        Assert.Equal(expected, actual.Except(readOnly, StringComparer.Ordinal).ToArray());
        Assert.Empty(readOnly.Except(actual, StringComparer.Ordinal));
        foreach (var operation in operations.Where(op => op.McpToolName is not null &&
                     PluginOperationMetadataCatalog.Resolve(op.OperationId).Effect != Protocol.ProtocolOperationEffect.ReadOnly))
        {
            Assert.Equal(expected.Contains(operation.McpToolName),
                PluginOperationExposurePolicy.Authorize(operation, configuration, null).IsAllowed);
        }
    }

    private static OperationDescriptor CreateDescriptor(string operationId) =>
        new(
            operationId,
            typeof(object),
            "ExecuteAsync",
            typeof(object),
            OperationVisibility.Both,
            []);

    private sealed record TestActionRequest(string? ActionType, long? ActionId);

    private sealed record TestPluginRequest(string PluginName, string Action);

    private sealed record TestLimitRequest(int? Limit);

    private sealed record TestTargetRequest(string GameObjectId);

    private sealed record TestScreenshotRequest(bool Save);

    private sealed record TestPackageRequest(string PluginName, string Action, bool SupervisorMode);
}
