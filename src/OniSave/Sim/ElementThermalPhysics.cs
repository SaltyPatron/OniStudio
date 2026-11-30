namespace OniSave.Sim;

/// <summary>
/// Controls how a material's spawn temperature is automatically selected relative to its phase transition points.
/// </summary>
public enum TemperatureMode
{
    /// <summary>
    /// As close to comfortable room temperature (21 °C / 294.15 K) as possible without crossing or coming dangerously close to a phase transition.
    /// </summary>
    StableRoomTemp,

    /// <summary>
    /// Centers bounded phases halfway between freezing/condensing and melting/boiling for maximum thermal margin.
    /// </summary>
    MidPhase,

    /// <summary>
    /// Uses ONI's built-in YAML <c>defaultTemperature</c>.
    /// </summary>
    GameDefault,

    /// <summary>
    /// Manual temperature set by the user.
    /// </summary>
    Custom,
}

public enum PhaseStability
{
    Stable,
    NearTransition,
    WillConvertLow,
    WillConvertHigh,
}

public readonly record struct PhaseStabilityReport(
    PhaseStability Status,
    string Summary,
    float SafeSuggestedK,
    float SafeMinK,
    float SafeMaxK);

/// <summary>
/// Phase-transition math derived directly from ONI's <c>elements/*.yaml</c> bounds (<c>lowTemp</c>, <c>highTemp</c>).
/// Ensures spawned materials remain strictly in their intended state without immediately flashing to gas or freezing solid.
/// </summary>
public static class ElementThermalPhysics
{
    /// <summary>Default target room temperature (21.0 °C = 294.15 K).</summary>
    public const float RoomTempK = 294.15f;

    /// <summary>Absolute zero offset for Celsius conversions.</summary>
    public const float KelvinOffset = 273.15f;

    /// <summary>
    /// Computes the safe non-converting temperature window <c>[SafeMinK, SafeMaxK]</c> inside an element's phase bounds,
    /// leaving a thermal buffer so ONI's ±3 °C phase-transition hysteresis and minor neighbor heat transfer won't flip its state.
    /// </summary>
    public static (float SafeMinK, float SafeMaxK) GetSafeWindowK(ElementMember element)
    {
        if (element.Kind.Equals("Vacuum", StringComparison.OrdinalIgnoreCase))
        {
            return (0f, 0f);
        }

        bool hasLow = element.LowTemp > 0.5f;
        bool hasHigh = element.HighTemp is > 0.5f and < 9999f;

        if (hasLow && hasHigh && element.HighTemp > element.LowTemp)
        {
            float span = element.HighTemp - element.LowTemp;
            float margin = Math.Clamp(span * 0.15f, 1f, 15f);
            float minK = element.LowTemp + margin;
            float maxK = element.HighTemp - margin;
            if (minK > maxK)
            {
                float mid = (element.LowTemp + element.HighTemp) * 0.5f;
                return (mid, mid);
            }

            return (minK, maxK);
        }

        if (hasLow)
        {
            // Gas or unbounded liquid (e.g., Steam condenses at 372.5 K -> safe above 382.5 K)
            return (element.LowTemp + 10f, 9999f);
        }

        if (hasHigh)
        {
            // Solid with melting point (e.g., Ice melts at 272.5 K -> safe below 262.5 K; SolidSuperCoolant melts at 2 K -> 1 K)
            float margin = Math.Min(10f, Math.Max(0.5f, element.HighTemp * 0.15f));
            float maxK = Math.Max(1f, element.HighTemp - margin);
            if (maxK >= element.HighTemp) maxK = element.HighTemp * 0.5f;
            return (Math.Min(1f, maxK), maxK);
        }

        return (1f, 9999f);
    }

    /// <summary>
    /// Returns a temperature as close to <paramref name="preferredK"/> (default 21 °C) as possible while staying strictly
    /// inside the element's stable, non-converting phase window.
    /// </summary>
    public static float ComputeStableTemperatureK(ElementMember element, float preferredK = RoomTempK)
    {
        if (element.Kind.Equals("Vacuum", StringComparison.OrdinalIgnoreCase))
        {
            return 0f;
        }

        (float safeMin, float safeMax) = GetSafeWindowK(element);
        float clamped = Math.Clamp(preferredK, safeMin, safeMax);
        return MathF.Round(clamped, 2);
    }

    /// <summary>
    /// Returns the midpoint of a bounded element's stable phase (maximum thermal safety margin against both freezing and boiling),
    /// or a comfortable safe offset for single-bounded elements.
    /// </summary>
    public static float ComputeMidPhaseTemperatureK(ElementMember element)
    {
        if (element.Kind.Equals("Vacuum", StringComparison.OrdinalIgnoreCase))
        {
            return 0f;
        }

        bool hasLow = element.LowTemp > 0.5f;
        bool hasHigh = element.HighTemp is > 0.5f and < 9999f;

        if (hasLow && hasHigh && element.HighTemp > element.LowTemp)
        {
            return MathF.Round((element.LowTemp + element.HighTemp) * 0.5f, 2);
        }

        if (hasLow)
        {
            return MathF.Round(Math.Max(RoomTempK, element.LowTemp + 25f), 2);
        }

        if (hasHigh)
        {
            float safeMax = Math.Max(1f, element.HighTemp - Math.Min(25f, element.HighTemp * 0.15f));
            return MathF.Round(Math.Min(RoomTempK, safeMax), 2);
        }

        return RoomTempK;
    }

    public static float ResolveTemperatureK(ElementMember element, TemperatureMode mode, float customK = RoomTempK)
    {
        return mode switch
        {
            TemperatureMode.StableRoomTemp => ComputeStableTemperatureK(element, RoomTempK),
            TemperatureMode.MidPhase => ComputeMidPhaseTemperatureK(element),
            TemperatureMode.GameDefault => element.DefaultTemperature > 0f ? element.DefaultTemperature : ComputeStableTemperatureK(element, RoomTempK),
            TemperatureMode.Custom => Math.Clamp(customK, 0.1f, 9999f),
            _ => ComputeStableTemperatureK(element, RoomTempK),
        };
    }

    /// <summary>
    /// Evaluates whether <paramref name="tempK"/> is stable, near a phase edge, or will immediately trigger a state change in ONI.
    /// </summary>
    public static PhaseStabilityReport Evaluate(ElementMember element, float tempK)
    {
        (float safeMin, float safeMax) = GetSafeWindowK(element);
        float suggested = ComputeStableTemperatureK(element, RoomTempK);
        float tempC = tempK - KelvinOffset;

        if (element.Kind.Equals("Vacuum", StringComparison.OrdinalIgnoreCase))
        {
            return new PhaseStabilityReport(PhaseStability.Stable, "Vacuum has no thermal mass.", 0f, 0f, 0f);
        }

        bool hasLow = element.LowTemp > 0.5f;
        bool hasHigh = element.HighTemp is > 0.5f and < 9999f;
        string lowVerb = element.Kind == "Gas" ? "condenses" : "freezes";
        string highVerb = element.Kind == "Solid" ? "melts" : "boils";
        string lowTarget = string.IsNullOrWhiteSpace(element.LowTempTransitionTarget) ? "lower phase" : element.LowTempTransitionTarget;
        string highTarget = string.IsNullOrWhiteSpace(element.HighTempTransitionTarget) ? "higher phase" : element.HighTempTransitionTarget;

        if (hasLow && tempK <= element.LowTemp)
        {
            return new PhaseStabilityReport(
                PhaseStability.WillConvertLow,
                $"Will convert! At {tempC:0.#} °C, {element.Name} {lowVerb} into {lowTarget} (below {element.LowTemp - KelvinOffset:0.#} °C).",
                suggested, safeMin, safeMax);
        }

        if (hasHigh && tempK >= element.HighTemp)
        {
            return new PhaseStabilityReport(
                PhaseStability.WillConvertHigh,
                $"Will convert! At {tempC:0.#} °C, {element.Name} {highVerb} into {highTarget} (above {element.HighTemp - KelvinOffset:0.#} °C).",
                suggested, safeMin, safeMax);
        }

        float lowWarn = hasLow && hasHigh ? Math.Min(5f, (element.HighTemp - element.LowTemp) * 0.12f) : 5f;
        float highWarn = hasLow && hasHigh
            ? Math.Min(5f, (element.HighTemp - element.LowTemp) * 0.12f)
            : Math.Min(5f, element.HighTemp * 0.10f);

        if (hasLow && tempK < element.LowTemp + lowWarn)
        {
            return new PhaseStabilityReport(
                PhaseStability.NearTransition,
                $"Near phase edge: only {tempK - element.LowTemp:0.#} °C above {lowVerb} → {lowTarget} ({element.LowTemp - KelvinOffset:0.#} °C).",
                suggested, safeMin, safeMax);
        }

        if (hasHigh && tempK > element.HighTemp - highWarn)
        {
            return new PhaseStabilityReport(
                PhaseStability.NearTransition,
                $"Near phase edge: only {element.HighTemp - tempK:0.#} °C below {highVerb} → {highTarget} ({element.HighTemp - KelvinOffset:0.#} °C).",
                suggested, safeMin, safeMax);
        }

        string bounds = (hasLow, hasHigh) switch
        {
            (true, true) => $"{element.LowTemp - KelvinOffset:0.#} °C ({lowTarget}) to {element.HighTemp - KelvinOffset:0.#} °C ({highTarget})",
            (true, false) => $"above {element.LowTemp - KelvinOffset:0.#} °C ({lowVerb} → {lowTarget})",
            (false, true) => $"below {element.HighTemp - KelvinOffset:0.#} °C ({highVerb} → {highTarget})",
            _ => "all temperatures",
        };

        return new PhaseStabilityReport(
            PhaseStability.Stable,
            $"Stable {element.Kind} at {tempC:0.#} °C  •  Safe range: {bounds}",
            suggested, safeMin, safeMax);
    }

    public static string FormatRangeCelsius(ElementMember element)
    {
        bool hasLow = element.LowTemp > 0.5f;
        bool hasHigh = element.HighTemp is > 0.5f and < 9999f;
        return (hasLow, hasHigh) switch
        {
            (true, true) => $"{element.LowTemp - KelvinOffset:0.#} °C .. {element.HighTemp - KelvinOffset:0.#} °C",
            (true, false) => $"> {element.LowTemp - KelvinOffset:0.#} °C",
            (false, true) => $"< {element.HighTemp - KelvinOffset:0.#} °C",
            _ => "Any temp",
        };
    }
}
