using DimensionalQuantities.Numerics;
using DimensionalQuantities.Units;

namespace DimensionalQuantities.Dimensions;

/// <summary>The exact powers of metres, kilograms, seconds, amperes, kelvin, moles and candelas.</summary>
public readonly record struct Dimension(
	Rational Length = default,
	Rational Mass = default,
	Rational Time = default,
	Rational ElectricCurrent = default,
	Rational Temperature = default,
	Rational AmountOfSubstance = default,
	Rational LuminousIntensity = default)
{
	private static readonly UnitDefinition _lengthUnit = new("Length", [new(AtomicUnits.Metre, prefixExponent: SiBasePrefixExponents.Length)]);
	private static readonly UnitDefinition _massUnit = new("Mass", [new(AtomicUnits.Gram, prefixExponent: SiBasePrefixExponents.Mass)]);
	private static readonly UnitDefinition _timeUnit = new("Time", [new(AtomicUnits.Second, prefixExponent: SiBasePrefixExponents.Time)]);
	private static readonly UnitDefinition _electricCurrentUnit = new("Current", [new(AtomicUnits.Amp, prefixExponent: SiBasePrefixExponents.ElectricCurrent)]);
	private static readonly UnitDefinition _temperatureUnit = new("Temperature", [new(AtomicUnits.Kelvin, prefixExponent: SiBasePrefixExponents.Temperature)]);
	private static readonly UnitDefinition _amountOfSubstanceUnit = new("AmountOfSubstance", [new(AtomicUnits.Mole, prefixExponent: SiBasePrefixExponents.AmountOfSubstance)]);
	private static readonly UnitDefinition _luminousIntensityUnit = new("LuminousIntensity", [new(AtomicUnits.Candela, prefixExponent: SiBasePrefixExponents.LuminousIntensity)]);

	public static Dimension operator *(Dimension left, Dimension right) => left.Multiply(right);
	public static Dimension operator /(Dimension left, Dimension right) => left.Divide(right);

	/// <summary>Pairs nonzero SI exponents with their quantity and unit names, in canonical SI axis order.</summary>
	internal IEnumerable<DimensionComponent> GetComponents()
	{
		if (Length != Rational.Zero)
		{
			yield return new(Length, _lengthUnit);
		}

		if (Mass != Rational.Zero)
		{
			yield return new(Mass, _massUnit);
		}

		if (Time != Rational.Zero)
		{
			yield return new(Time, _timeUnit);
		}

		if (ElectricCurrent != Rational.Zero)
		{
			yield return new(ElectricCurrent, _electricCurrentUnit);
		}

		if (Temperature != Rational.Zero)
		{
			yield return new(Temperature, _temperatureUnit);
		}

		if (AmountOfSubstance != Rational.Zero)
		{
			yield return new(AmountOfSubstance, _amountOfSubstanceUnit);
		}

		if (LuminousIntensity != Rational.Zero)
		{
			yield return new(LuminousIntensity, _luminousIntensityUnit);
		}
	}

	internal UnitExpression GetSiExpression() => new(GetComponents()
		.Select(component => component.Unit.Expression.Terms.Single() with { Power = component.Exponent }).ToArray());

	/// <summary>Formats the SI base units with superscript powers, or 1 for a dimensionless quantity.</summary>
	public override string ToString() => this == default ? "1" : GetSiExpression().GetSymbol();

	/// <summary>Adds corresponding exponents.</summary>
	public Dimension Multiply(Dimension other) => new(
		Length + other.Length,
		Mass + other.Mass,
		Time + other.Time,
		ElectricCurrent + other.ElectricCurrent,
		Temperature + other.Temperature,
		AmountOfSubstance + other.AmountOfSubstance,
		LuminousIntensity + other.LuminousIntensity);

	/// <summary>Subtracts corresponding exponents.</summary>
	public Dimension Divide(Dimension other) => new(
		Length - other.Length,
		Mass - other.Mass,
		Time - other.Time,
		ElectricCurrent - other.ElectricCurrent,
		Temperature - other.Temperature,
		AmountOfSubstance - other.AmountOfSubstance,
		LuminousIntensity - other.LuminousIntensity);

	/// <summary>Scales exponents by an exact rational power.</summary>
	public Dimension Pow(Rational power) => new(Length * power, Mass * power, Time * power, ElectricCurrent * power, Temperature * power, AmountOfSubstance * power, LuminousIntensity * power);

	/// <summary>
	/// Divides exponents by a positive root degree.
	/// Nonpositive degrees throw ArgumentOutOfRangeException.
	/// </summary>
	public Dimension Root(int degree)
	{
		if (degree <= 0)
		{
			throw new ArgumentOutOfRangeException(nameof(degree));
		}

		return Pow(new(1, degree));
	}
}
