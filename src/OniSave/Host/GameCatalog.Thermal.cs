using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace OniSave.Host;

public sealed partial class GameCatalog
{
    public sealed record ThermalLimits(float HotK, float ColdK, float BodyHotK, float BodyColdK,
        float AverageSeconds, float DelaySeconds, float DamageRate, float DamageInterval,
        float WarmKw, float ColdKw, float AtmoHeat, float AtmoCold, float LeadHeat, float LeadCold);

    // Do not instantiate state machines. Their constructors expect a running Unity scene.
    public static ThermalLimits ReadThermalLimits(GameAssemblies game)
    {
        using var stream = File.OpenRead(Path.Combine(game.ManagedDirectory, "Assembly-CSharp.dll"));
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();

        Dictionary<string, float> Initializers(string type)
        {
            var result = new Dictionary<string, float>();
            var handle = (TypeDefinitionHandle)MetadataTokens.EntityHandle(game.Require(type).MetadataToken);
            foreach (var method in reader.GetTypeDefinition(handle).GetMethods())
            {
                var ctor = reader.GetMethodDefinition(method);
                if (reader.GetString(ctor.Name) != ".ctor") continue;
                var ops = DecodeRichIL(reader, pe.GetMethodBody(ctor.RelativeVirtualAddress).GetILReader(), []);
                for (int i = 1; i < ops.Count; i++)
                {
                    if (ops[i] is { Kind: RichKind.Stfld, MemberName: string name } &&
                        ops[i - 1] is { Kind: RichKind.PushConst, Value: float value })
                        result[name] = value;
                }
            }
            return result;
        }

        float Static(string type, string field)
        {
            var f = game.Require(type).GetField(field, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                ?? throw new MissingFieldException(type, field);
            return Convert.ToSingle(f.GetValue(null));
        }

        const string damage = "ScaldingMonitor", air = "ExternalTemperatureMonitor", suit = "TUNING.EQUIPMENT+SUITS";
        var limits = Initializers("ScaldingMonitor+Def");
        var body = Initializers("TemperatureMonitor+Instance");
        return new(limits["defaultScaldingTreshold"], limits["defaultScoldingTreshold"],
            body["HyperthermiaThreshold"], body["HypothermiaThreshold"],
            Static(damage, "TEMPERATURE_AVERAGING_RANGE"), Static(damage, "TRANSITION_TO_DELAY"),
            Static(damage, "SCALDING_DAMAGE_AMOUNT"), Static(damage, "MIN_SCALD_INTERVAL"),
            Static(air, "EXTERNAL_WARM_THRESHOLD"), Static(air, "EXTERNAL_COLD_THRESHOLD"),
            Static(suit, "ATMOSUIT_SCALDING"), Static(suit, "ATMOSUIT_SCOLDING"),
            Static(suit, "LEADSUIT_SCALDING"), Static(suit, "LEADSUIT_SCOLDING"));
    }
}
