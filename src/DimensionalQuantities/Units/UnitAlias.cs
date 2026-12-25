namespace DimensionalQuantities.Units;

/// <summary>A named unit for displaying and entering absolute quantities.</summary>
public sealed record UnitAlias
{
	private readonly double _scale;
	private readonly double _offsetBeforeScale;

	/// <summary>Defines a conversion to coherent SI by adding the offset before multiplying by the scale.</summary>
	public UnitAlias(string symbol, double scale, double offsetBeforeScale = 0)
	{
		Symbol = symbol;
		_scale = scale;
		_offsetBeforeScale = offsetBeforeScale;
	}

	/// <summary>The unit symbol, including prefixes and powers.</summary>
	public string Symbol { get; }

	/// <summary>Converts a coherent SI magnitude to a reading in this unit.</summary>
	public double FromSiBaseUnit(double value) => value / _scale - _offsetBeforeScale;

	/// <summary>Converts a reading in this unit to a coherent SI magnitude.</summary>
	public double ToSiBaseUnit(double value) => (value + _offsetBeforeScale) * _scale;
}
