#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public class PavXConfigData
{
    public string ip;
    public int port;
    public string password;
    public string nickname;
    public Color userColor;
    public int maxPlayers;
    public int syncInterval;
}
#endif
