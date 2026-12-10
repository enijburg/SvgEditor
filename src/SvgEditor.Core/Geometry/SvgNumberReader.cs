using System.Globalization;

namespace SvgEditor.Core.Geometry;

/// <summary>Reads SVG numbers, including compact signs, decimals and scientific notation.</summary>
internal sealed class SvgNumberReader(string source)
{
    private int _position;

    public bool End
    {
        get { SkipWhitespace(); return _position == source.Length; }
    }

    public char Peek
    {
        get { SkipWhitespace(); return _position < source.Length ? source[_position] : '\0'; }
    }

    public void SkipWhitespace()
    {
        while (_position < source.Length && source[_position] is ' ' or '\t' or '\r' or '\n')
            _position++;
    }

    public char ReadCharacter()
    {
        if (End) throw new FormatException("Unexpected end of SVG geometry.");
        return source[_position++];
    }

    public void Expect(char expected)
    {
        if (ReadCharacter() != expected)
            throw new FormatException($"Expected '{expected}' in SVG geometry.");
    }

    public string ReadName()
    {
        SkipWhitespace();
        var start = _position;
        while (_position < source.Length && char.IsAsciiLetter(source[_position]))
            _position++;
        if (start == _position) throw new FormatException("Expected SVG transform name.");
        return source[start.._position];
    }

    private void ReadSeparator(bool allowComma)
    {
        SkipWhitespace();
        if (allowComma && _position < source.Length && source[_position] == ',')
        {
            _position++;
            SkipWhitespace();
        }
    }

    public double ReadNumber(bool allowComma = true)
    {
        ReadSeparator(allowComma);
        var start = _position;
        if (_position < source.Length && source[_position] is '+' or '-')
            _position++;
        var digits = ReadDigits();
        if (_position < source.Length && source[_position] == '.')
        {
            _position++;
            digits += ReadDigits();
        }

        if (digits == 0) throw new FormatException("Expected SVG number.");
        if (_position < source.Length && source[_position] is 'e' or 'E')
        {
            _position++;
            if (_position < source.Length && source[_position] is '+' or '-')
                _position++;
            if (ReadDigits() == 0) throw new FormatException("Invalid SVG exponent.");
        }

        if (!double.TryParse(source.AsSpan(start, _position - start), NumberStyles.Float,
            CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
            throw new FormatException("SVG number is not finite.");

        return value;
    }

    public bool ReadFlag()
    {
        ReadSeparator(true);
        return ReadCharacter() switch
        {
            '0' => false,
            '1' => true,
            _ => throw new FormatException("SVG arc flags must be 0 or 1.")
        };
    }

    private int ReadDigits()
    {
        var start = _position;
        while (_position < source.Length && char.IsAsciiDigit(source[_position]))
            _position++;
        return _position - start;
    }
}
