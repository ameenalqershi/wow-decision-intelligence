using AdvancedResearch.Blocks;
namespace AdvancedResearch.Search;
internal sealed record SearchWire(string Schema,string ModelSha256,BlockPlan Plan,string[] Multipliers,string[]? Point);
