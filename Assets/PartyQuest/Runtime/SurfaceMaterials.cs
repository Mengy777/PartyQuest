using System;
using UnityEngine;

namespace PartyQuest
{
    public static class SurfaceMaterials
    {
        private static Shader surface;

        public static Material Create(Color color, bool floor = false)
        {
            if (surface == null) surface = Resources.Load<Shader>("PartyQuestSurface");
            if (surface == null || !surface.isSupported)
                throw new InvalidOperationException("PartyQuest surface shader is unavailable.");
            var material = new Material(surface) { color = color };
            material.SetFloat("_FloorPattern", floor ? 1f : 0f);
            return material;
        }
    }
}
