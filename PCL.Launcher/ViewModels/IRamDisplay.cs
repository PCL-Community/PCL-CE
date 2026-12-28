namespace PCL;

public interface IRamDisplay
{
    string RamUsedText { get; }
    string RamTotalText { get; }
    string RamGameText { get; }
}