using Xaplix.Helpers;

namespace Xaplix.Models;

public sealed class ProcessItem
{
    public ProcessItem(string name, int id, long memoryBytes)
    {
        Name = name;
        Id = id;
        MemoryBytes = memoryBytes;
        MemoryText = ByteFormatter.Format(memoryBytes);
    }

    public string Name { get; }
    public int Id { get; }
    public long MemoryBytes { get; }
    public string MemoryText { get; }
}
