using System;
using UnityEngine;

namespace PartyQuest
{
    public enum MapVariant { Base = 0, Winter = 1 }

    public static class MapVariantSettings
    {
        private const string Key = "PartyQuest.MapVariant";

        public static MapVariant Read()
        {
            return PlayerPrefs.GetInt(Key, 0) == 1 ? MapVariant.Winter : MapVariant.Base;
        }

        public static void Save(MapVariant variant)
        {
            PlayerPrefs.SetInt(Key, (int)variant);
            PlayerPrefs.Save();
        }
    }

}
