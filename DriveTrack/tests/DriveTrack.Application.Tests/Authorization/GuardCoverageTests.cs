using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using DriveTrack.Application;
using DriveTrack.Application.Authorization;
using DriveTrack.Domain.Accounts;

namespace DriveTrack.Application.Tests.Authorization;

/// <summary>
/// Reads compiled IL to prove every public Application service method calls the guard. Async
/// methods are scanned through their state machine's MoveNext, where the real code lives.
/// </summary>
public class GuardCoverageTests
{
    private static readonly Dictionary<short, OpCode> OpCodesByValue = typeof(OpCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Select(field => field.GetValue(null))
        .OfType<OpCode>()
        .ToDictionary(opCode => opCode.Value);

    // Also matches by interface name, so a capability class with any name is still scanned.
    private static readonly Type[] Services = ApplicationAssembly.Assembly
        .GetTypes()
        .Where(type => type is { IsClass: true, IsAbstract: false })
        .Where(IsService)
        .OrderBy(type => type.Name, StringComparer.Ordinal)
        .ToArray();

    [Fact]
    public void There_are_application_services_to_scan()
    {
        // An empty set would make every assertion below vacuously true.
        Assert.NotEmpty(Services);
    }

    [Fact]
    public void Every_public_service_method_calls_the_guard_or_is_an_allowlisted_entry_point()
    {
        var offenders = new List<string>();

        foreach (var service in Services)
        {
            foreach (var method in PublicMethodsOf(service))
            {
                var name = service.Name + "." + method.Name;

                if (PublicEntryPoints.Methods.Contains(name))
                {
                    continue;
                }

                if (!CallsTheGuard(method))
                {
                    offenders.Add(name);
                }
            }
        }

        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_allowlisted_entry_point_resolves_to_a_method()
    {
        var declared = Services
            .SelectMany(service => PublicMethodsOf(service).Select(method => service.Name + "." + method.Name))
            .ToHashSet(StringComparer.Ordinal);

        var dangling = PublicEntryPoints.Methods
            .Where(entry => !declared.Contains(entry))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(dangling);
    }

    [Fact]
    public void The_allowlist_is_exactly_registration_and_sign_in()
    {
        Assert.Equal(
            ["UserService.RegisterClientAsync", "UserService.SignInAsync"],
            PublicEntryPoints.Methods.Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Every_public_application_class_is_either_scanned_or_named_as_a_blind_spot()
    {
        // IsVisible, not IsPublic: IsPublic is false for public nested types, which would slip through.
        var unaccounted = ApplicationAssembly.Assembly
            .GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false, IsVisible: true })
            .Where(type => !Services.Contains(type))
            .Where(type => !NoCaller.Contains(type.Name))
            .Where(type => !IsInert(type))
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(unaccounted);
    }

    [Fact]
    public void The_named_blind_spot_is_exactly_the_one_component_no_adapter_can_reach()
    {
        // DeliverySideEffectRunner runs already-authorized work on the hosted worker, with no caller to
        // guard.
        Assert.Equal(["DeliverySideEffectRunner"], NoCaller.Order(StringComparer.Ordinal).ToArray());

        var runner = ApplicationAssembly.Assembly.GetType(
            "DriveTrack.Application.Deliveries.SideEffects.DeliverySideEffectRunner");

        Assert.NotNull(runner);
        Assert.DoesNotContain(runner, Services);
    }

    [Fact]
    public void A_method_with_no_guard_call_is_actually_detected()
    {
        // Proves the detector can fail.
        var unguarded = typeof(GuardCoverageProbe).GetMethod(nameof(GuardCoverageProbe.UnguardedAsync))!;
        var guarded = typeof(GuardCoverageProbe).GetMethod(nameof(GuardCoverageProbe.GuardedAsync))!;

        Assert.False(CallsTheGuard(unguarded));
        Assert.True(CallsTheGuard(guarded));
    }

    private static readonly IReadOnlySet<string> NoCaller =
        new HashSet<string>(StringComparer.Ordinal) { "DeliverySideEffectRunner" };

    private static bool IsInert(Type type) =>
        type.GetMethod("<Clone>$", BindingFlags.Public | BindingFlags.Instance) is not null
        || typeof(FluentValidation.IValidator).IsAssignableFrom(type)
        || typeof(Exception).IsAssignableFrom(type)
        || typeof(IAccessGuard).IsAssignableFrom(type);

    private static bool IsService(Type type) =>
        type.Name.EndsWith("Service", StringComparison.Ordinal)
        || type.GetInterfaces().Any(contract =>
            contract.Assembly == ApplicationAssembly.Assembly
            && contract.Name.EndsWith("Service", StringComparison.Ordinal));

    // Inherited methods are included, or moving a method to a base class would dodge the guard rule.
    private static IEnumerable<MethodInfo> PublicMethodsOf(Type service) =>
        service
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(method => !method.IsSpecialName && method.DeclaringType != typeof(object))
            .OrderBy(method => method.Name, StringComparer.Ordinal);

    private static bool CallsTheGuard(MethodInfo method)
    {
        var target = Target(method);
        var body = target.GetMethodBody();

        if (body is null)
        {
            return false;
        }

        var il = body.GetILAsByteArray();

        if (il is null)
        {
            return false;
        }

        var typeArguments = target.DeclaringType?.IsGenericType == true
            ? target.DeclaringType.GetGenericArguments()
            : null;

        var methodArguments = target.IsGenericMethodDefinition
            ? target.GetGenericArguments()
            : null;

        foreach (var token in CallTokens(il))
        {
            MethodBase? callee;

            try
            {
                callee = target.Module.ResolveMethod(token, typeArguments, methodArguments);
            }
            catch (ArgumentException)
            {
                // An unresolvable token is not a guard call; throwing would blame the service.
                continue;
            }

            if (callee?.DeclaringType == typeof(IAccessGuard))
            {
                return true;
            }
        }

        return false;
    }

    private static MethodBase Target(MethodInfo method)
    {
        var stateMachine = method.GetCustomAttribute<AsyncStateMachineAttribute>();

        if (stateMachine is null)
        {
            return method;
        }

        return stateMachine.StateMachineType.GetMethod(
                   "MoveNext",
                   BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
               ?? method;
    }

    // A real IL walk, not a byte-pattern scan: 0x28 appears inside operands too.
    private static IEnumerable<int> CallTokens(byte[] il)
    {
        var offset = 0;

        while (offset < il.Length)
        {
            short value;

            if (il[offset] == 0xFE && offset + 1 < il.Length)
            {
                value = unchecked((short)(0xFE00 + il[offset + 1]));
                offset += 2;
            }
            else
            {
                value = il[offset];
                offset += 1;
            }

            if (!OpCodesByValue.TryGetValue(value, out var opCode))
            {
                yield break;
            }

            if ((opCode == OpCodes.Call || opCode == OpCodes.Callvirt) && offset + 4 <= il.Length)
            {
                yield return BitConverter.ToInt32(il, offset);
            }

            var operandSize = OperandSize(opCode, il, offset);

            if (operandSize < 0)
            {
                yield break;
            }

            offset += operandSize;
        }
    }

    private static int OperandSize(OpCode opCode, byte[] il, int offset) => opCode.OperandType switch
    {
        OperandType.InlineNone => 0,
        OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
        OperandType.InlineVar => 2,
        OperandType.InlineBrTarget
            or OperandType.InlineField
            or OperandType.InlineI
            or OperandType.InlineMethod
            or OperandType.InlineSig
            or OperandType.InlineString
            or OperandType.InlineTok
            or OperandType.InlineType
            or OperandType.ShortInlineR => 4,
        OperandType.InlineI8 or OperandType.InlineR => 8,
        OperandType.InlineSwitch => offset + 4 <= il.Length
            ? 4 + (4 * BitConverter.ToInt32(il, offset))
            : -1,
        _ => -1,
    };
}

public sealed class GuardCoverageProbe(IAccessGuard guard)
{
    // Awaits before the call so the state-machine detour is exercised.
    public async Task GuardedAsync(DriveTrack.Domain.Accounts.UserId userId)
    {
        await Task.Yield();

        guard.RequireSelf(userId);
    }

    public async Task UnguardedAsync(DriveTrack.Domain.Accounts.UserId userId)
    {
        await Task.Yield();

        GC.KeepAlive(userId);
    }
}
