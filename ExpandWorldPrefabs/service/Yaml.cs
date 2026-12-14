using System;
using System.Collections.Generic;
using System.IO;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Service;

public class Yaml
{
  public class MixedFileEntries
  {
    public List<ExpandWorld.Prefab.RuleYaml> ScriptEntries = [];
    public List<Data.DataYaml> DataEntries = [];
    public List<ExpandWorld.Prefab.ConfigYaml> ConfigEntries = [];
  }

  // Parse an already read text snapshot; never reads or modifies files.
  public static bool ParseMixed(string file, string content, out MixedFileEntries result, out string error) =>
    ParseMixed(file, content, out result, out error, allowFallback: true);

  internal static bool ParseMixed(string file, string content, out MixedFileEntries result, out string error, bool allowFallback)
  {
    result = new MixedFileEntries();
    error = "";
    var parsed = new MixedFileEntries();
    try
    {
      var split = SplitMixed(content);
      if (split.ScriptLines.Count == 0 && split.DataLines.Count == 0 && split.ConfigLines.Count == 0)
        return Deserialize<ExpandWorld.Prefab.RuleYaml>(file, content, out _, out error, allowFallback);
      if (split.ScriptLines.Count > 0)
      {
        if (!Deserialize(file, string.Join("\n", split.ScriptLines), out List<ExpandWorld.Prefab.RuleYaml> rules, out error, allowFallback, normalizeFilters: true)) return false;
        parsed.ScriptEntries = rules;
        parsed.DataEntries.AddRange(ExpandWorld.Prefab.DataField.Hoist(rules, file));
      }
      if (split.DataLines.Count > 0)
      {
        if (!Deserialize(file, string.Join("\n", split.DataLines), out List<Data.DataYaml> data, out error, allowFallback)) return false;
        parsed.DataEntries.InsertRange(0, data);
      }
      if (split.ConfigLines.Count > 0)
      {
        if (!Deserialize(file, string.Join("\n", split.ConfigLines), out List<ExpandWorld.Prefab.ConfigYaml> config, out error, allowFallback)) return false;
        parsed.ConfigEntries = config;
      }
      result = parsed;
      return true;
    }
    catch (Exception ex)
    {
      error = ex.GetType().Name + ": " + ex.Message;
      return false;
    }
  }

  private class MixedSplit
  {
    public List<string> ScriptLines = [];
    public List<string> DataLines = [];
    public List<string> ConfigLines = [];
  }

  private static MixedSplit SplitMixed(string content)
  {
    var split = new MixedSplit();
    List<string> pending = [];
    List<string> block = [];
    using var reader = new StringReader(content);
    string? line;
    while ((line = reader.ReadLine()) != null)
    {
      if (IsTopLevelListItem(line))
      {
        if (block.Count > 0)
          AddMixedBlock(split, block);
        block = [];
        if (pending.Count > 0)
        {
          block.AddRange(pending);
          pending.Clear();
        }
        block.Add(line);
      }
      else
      {
        if (block.Count == 0)
          pending.Add(line);
        else
          block.Add(line);
      }
    }
    if (block.Count > 0)
      AddMixedBlock(split, block);
    return split;
  }

  private static void AddMixedBlock(MixedSplit split, List<string> block)
  {
    var key = GetBlockKey(block);
    if (string.Equals(key, "config", StringComparison.OrdinalIgnoreCase))
      split.ConfigLines.AddRange(block);
    else if (string.Equals(key, "name", StringComparison.OrdinalIgnoreCase)
      || string.Equals(key, "valueGroup", StringComparison.OrdinalIgnoreCase)
      || string.Equals(key, "value", StringComparison.OrdinalIgnoreCase))
      split.DataLines.AddRange(block);
    else
      split.ScriptLines.AddRange(block);
  }

  private static bool IsTopLevelListItem(string line)
  {
    var raw = line.Length > 0 && line[0] == '\uFEFF' ? line.Substring(1) : line;
    return raw.StartsWith("- ");
  }

  private static string? GetBlockKey(List<string> block)
  {
    foreach (var line in block)
      if (ParseBlockKey(line) is { } key)
        return key;
    return null;
  }

  private static string? ParseBlockKey(string line)
  {
    var comment = line.IndexOf('#');
    var noComment = (comment < 0 ? line : line.Substring(0, comment)).Trim();
    if (noComment.Length == 0) return null;
    if (noComment.StartsWith("- "))
      noComment = noComment.Substring(2).TrimStart();
    if (noComment.Length == 0 || noComment.StartsWith("-")) return null;
    var index = noComment.IndexOf(':');
    if (index <= 0) return null;
    var key = noComment.Substring(0, index).Trim();
    if (key.Length == 0) return null;
    if (key.StartsWith("\"") && key.EndsWith("\"") && key.Length > 1)
      key = key.Substring(1, key.Length - 2);
    return key;
  }

  private static IDeserializer Deserializer() => new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).WithTypeConverter(new ExpandWorld.Prefab.FlexibleYamlConverter()).Build();
  private static IDeserializer DeserializerUnSafe() => new DeserializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).WithTypeConverter(new ExpandWorld.Prefab.FlexibleYamlConverter()).IgnoreUnmatchedProperties().Build();

  private static bool Deserialize<T>(string file, string text, out List<T> result, out string error, bool allowFallback, bool normalizeFilters = false)
  {
    IParser CreateParser() => normalizeFilters ? new FilterShorthand(text) : new Parser(new StringReader(text));
    error = "";
    try
    {
      result = Deserializer().Deserialize<List<T>>(CreateParser()) ?? [];
      return true;
    }
    catch (Exception strictError) when (allowFallback)
    {
      try
      {
        result = DeserializerUnSafe().Deserialize<List<T>>(CreateParser()) ?? [];
      }
      catch (Exception ex)
      {
        result = [];
        error = ex.GetType().Name + ": " + ex.Message;
        return false;
      }
      // Retain the original diagnostic when unknown YAML fields are ignored.
      Log.Error($"{Path.GetFileName(file)}: {strictError.Message}");
      return true;
    }
  }

  public static Dictionary<string, string> DeserializeData(string raw)
  {
    try
    {
      return Deserializer().Deserialize<Dictionary<string, string>>(raw) ?? [];
    }
    catch
    {
      try
      {
        return DeserializerUnSafe().Deserialize<Dictionary<string, string>>(raw) ?? [];
      }
      catch (Exception)
      {
        return [];
      }
    }
  }
  public static string SerializeData(Dictionary<string, string> data)
  {
    var serializer = new SerializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build();
    return serializer.Serialize(data);
  }
}
