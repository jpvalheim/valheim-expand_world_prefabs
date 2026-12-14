using System.Collections.Generic;
using System.IO;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Service;

internal sealed class FilterShorthand(string yaml) : IParser
{
  private readonly IEnumerator<ParsingEvent> events = Read(new Parser(new StringReader(yaml))).GetEnumerator();
  public ParsingEvent? Current { get; private set; }

  public bool MoveNext() => (Current = events.MoveNext() ? events.Current : null) != null;

  private static IEnumerable<ParsingEvent> Read(IParser parser)
  {
    parser.MoveNext();
    while (parser.Current != null)
      foreach (var item in ReadNode(parser)) yield return item;
  }

  private static IEnumerable<ParsingEvent> ReadNode(IParser parser, bool isKey = false)
  {
    if (parser.Current is MappingStart)
    {
      yield return Take(parser);
      while (parser.Current is not MappingEnd)
      {
        bool wrap = false;
        if (parser.Current is Scalar { Value: "filter" or "bannedFilter" } field)
        {
          parser.MoveNext();
          yield return new Scalar(field.Anchor, field.Tag, field.Value + "s", field.Style, field.IsPlainImplicit, field.IsQuotedImplicit, field.Start, field.End, isKey: true);
          wrap = parser.Current is AnchorAlias || parser.Current is Scalar value && !IsEmpty(value);
        }
        else
          foreach (var item in ReadNode(parser, isKey: true)) yield return item;

        if (wrap) yield return new SequenceStart(AnchorName.Empty, TagName.Empty, true, SequenceStyle.Block);
        foreach (var item in ReadNode(parser)) yield return item;
        if (wrap) yield return new SequenceEnd();
      }
    }
    else if (parser.Current is SequenceStart)
    {
      yield return Take(parser);
      while (parser.Current is not SequenceEnd)
        foreach (var item in ReadNode(parser)) yield return item;
    }
    yield return Take(parser, isKey);
  }

  private static bool IsEmpty(Scalar value) =>
    value.Value.Length == 0 && value.Style == ScalarStyle.Plain && value.Tag.IsEmpty;

  private static ParsingEvent Take(IParser parser, bool isKey = false)
  {
    var item = parser.Current ?? throw new YamlException("Unexpected end of YAML while normalizing filter shorthand.");
    parser.MoveNext();
    if (item is Scalar scalar)
    {
      if (IsEmpty(scalar))
        return new Scalar(scalar.Anchor, scalar.Tag, "null", ScalarStyle.Plain, true, false, scalar.Start, scalar.End, isKey || scalar.IsKey);
      if (isKey && !scalar.IsKey)
        return new Scalar(scalar.Anchor, scalar.Tag, scalar.Value, scalar.Style, scalar.IsPlainImplicit, scalar.IsQuotedImplicit, scalar.Start, scalar.End, isKey: true);
    }
    return item;
  }
}
