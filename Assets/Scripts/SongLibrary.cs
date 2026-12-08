using System.Collections.Generic;
using UnityEngine;

// Danh sách các chart hiện trong màn chọn bài. Đặt ở Assets/Resources/SongLibrary.asset.
[CreateAssetMenu(menuName = "Rhythm/Song Library", fileName = "SongLibrary")]
public class SongLibrary : ScriptableObject
{
    public List<SongChart> charts = new List<SongChart>();
}
