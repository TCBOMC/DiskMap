using System;

namespace DiskMap.Services;

/// <summary>Read access to the tree nodes shared by the final result and the live scan mirror.</summary>
public unsafe interface IScanData
{
    int Count { get; }
    DmNode* NodePtr { get; }
    ref readonly DmNode GetNode(int index);
    string GetPath(int index);
    string GetName(int index);
}
