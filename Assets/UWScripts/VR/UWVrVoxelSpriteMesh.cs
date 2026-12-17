using System.Collections.Generic;
using UnityEngine;
using UWDataImport;
using UWDataImport.UWData;

/// <summary>
/// Converts runtime OBJECTS.GR pixel sprites (UWTexture) into crisp, greedy-culled 3D voxel meshes
/// with per-vertex colors for VR held weapons and shields.
///
/// Works identically for Ultima Underworld I and II using UWTextureFactory.Colours (which respects
/// both games' transparency rules and the active colour-vision filter). Each voxel mesh is built in
/// canonical grip space:
///   - Origin (0, 0, 0) = palm grip / mount anchor
///   - +Z = weapon forward (blade tip / barrel / bow aim direction)
///   - +Y = weapon up (top edge / bow stave axis)
///   - +X = weapon thickness / side axis
/// </summary>
public static class UWVrVoxelSpriteMesh
{
    public enum ArchetypeEnum
    {
        Melee,
        Bow,
        Crossbow,
        Sling,
        Shield
    }

    private struct CacheKey : System.IEquatable<CacheKey>
    {
        public bool IsUw2;
        public int ObjectId;
        public int ColourVersion;
        public ArchetypeEnum Archetype;

        public bool Equals(CacheKey pOOther)
        {
            return IsUw2 == pOOther.IsUw2
                && ObjectId == pOOther.ObjectId
                && ColourVersion == pOOther.ColourVersion
                && Archetype == pOOther.Archetype;
        }

        public override bool Equals(object pOObj)
        {
            return pOObj is CacheKey lOKey && Equals(lOKey);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int liHash = IsUw2 ? 17 : 31;
                liHash = (liHash * 397) ^ ObjectId;
                liHash = (liHash * 397) ^ ColourVersion;
                liHash = (liHash * 397) ^ (int)Archetype;
                return liHash;
            }
        }
    }

    private static readonly Dictionary<CacheKey, Mesh> msOCache = new Dictionary<CacheKey, Mesh>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void fResetStatic()
    {
        ClearCache();
    }

    /// <summary>Destroys all cached voxel meshes (e.g. on domain reload or game switch).</summary>
    public static void ClearCache()
    {
        foreach (KeyValuePair<CacheKey, Mesh> lOPair in msOCache)
        {
            if (lOPair.Value != null)
            {
                if (Application.isPlaying)
                    Object.Destroy(lOPair.Value);
                else
                    Object.DestroyImmediate(lOPair.Value);
            }
        }

        msOCache.Clear();
    }

    /// <summary>Classifies an equipment object id into its VR voxel orientation/scale archetype.</summary>
    public static ArchetypeEnum GetArchetype(int piObjectId)
    {
        if (UWPlayerCritterRow.IsShield(piObjectId))
            return ArchetypeEnum.Shield;

        if (piObjectId == 0x19 || piObjectId == 0x1F)
            return ArchetypeEnum.Bow;

        if (piObjectId == 0x1A)
            return ArchetypeEnum.Crossbow;

        if (piObjectId == 0x18)
            return ArchetypeEnum.Sling;

        return ArchetypeEnum.Melee;
    }

    /// <summary>
    /// Returns a cached 3D voxel mesh for the given object id from OBJECTS.GR, building it on demand.
    /// Returns null if the object has no sprite in the loaded game data.
    /// </summary>
    public static Mesh GetOrBuild(DataImport pOData, int piObjectId)
    {
        if (pOData == null || pOData.Textures == null || piObjectId < 0)
            return null;

        ArchetypeEnum leArchetype = GetArchetype(piObjectId);
        CacheKey lOKey = new CacheKey
        {
            IsUw2 = UWGameRun.IsSecondGame,
            ObjectId = piObjectId,
            ColourVersion = UWColourVision.Version,
            Archetype = leArchetype
        };

        if (msOCache.TryGetValue(lOKey, out Mesh lOCached))
        {
            if (lOCached != null)
                return lOCached;

            msOCache.Remove(lOKey);
        }

        UWTexture lOSource = UWObjectAppearance.Picture(pOData.Textures, piObjectId);

        if (lOSource == null || lOSource.Width <= 0 || lOSource.Height <= 0 || lOSource.IsEmptyEntry)
            return null;

        Color32[] lOPixels = UWTextureFactory.Colours(lOSource);

        if (lOPixels == null || lOPixels.Length < lOSource.Width * lOSource.Height)
            return null;

        float lfTargetMeters = fGetTargetLengthMeters(pOData, piObjectId, leArchetype);
        Mesh lOBuilt = fBuildVoxelMesh(lOPixels, lOSource.Width, lOSource.Height, leArchetype, lfTargetMeters, piObjectId);

        if (lOBuilt != null)
            msOCache[lOKey] = lOBuilt;

        return lOBuilt;
    }

    /// <summary>Computes a realistic real-world VR size in meters from OBJECTS.DAT / COMOBJ.DAT properties.</summary>
    private static float fGetTargetLengthMeters(DataImport pOData, int piObjectId, ArchetypeEnum peArchetype)
    {
        switch (peArchetype)
        {
            case ArchetypeEnum.Bow:
                return 0.88f;
            case ArchetypeEnum.Crossbow:
                return 0.56f;
            case ArchetypeEnum.Sling:
                return 0.34f;
            case ArchetypeEnum.Shield:
                return 0.46f;
        }

        // Melee weapon length: derive sensibly from attack speed / damage / mass so daggers stay compact
        // (~0.40m), standard swords/axes/maces feel sturdy (~0.66m), and heavy battle axes/greatswords reach ~0.82m.
        float lfLength = 0.66f;

        if (pOData.ObjectClassProperties != null
            && pOData.ObjectClassProperties.TryGetMeleeWeapon(piObjectId, out UWObjectClassProperties.MeleeWeapon lOMelee))
        {
            int liBestDamage = Mathf.Max(lOMelee.SlashDamage, Mathf.Max(lOMelee.BashDamage, lOMelee.StabDamage));
            int liSpeed = lOMelee.AttackSpeed > 0 ? lOMelee.AttackSpeed : 15;

            // Fast low-damage weapons (daggers: speed ~25-30) -> shorter; slow heavy weapons (battle axe: speed ~5-8) -> longer.
            float lfHeft = Mathf.Clamp01((26f - liSpeed) / 20f);
            float lfPower = Mathf.Clamp01((liBestDamage - 4f) / 16f);
            lfLength = Mathf.Lerp(0.38f, 0.84f, (lfHeft * 0.6f) + (lfPower * 0.4f));
        }

        return Mathf.Clamp(lfLength, 0.36f, 0.86f);
    }

    private static Mesh fBuildVoxelMesh(
        Color32[] pOPixels,
        int piWidth,
        int piHeight,
        ArchetypeEnum peArchetype,
        float pfTargetLengthMeters,
        int piObjectId)
    {
        // 1. Collect opaque pixel stats (bounds + centroid + 2D covariance for principal axis alignment).
        int liCount = 0;
        float lfSumX = 0f;
        float lfSumY = 0f;
        int liMinX = piWidth;
        int liMaxX = -1;
        int liMinY = piHeight;
        int liMaxY = -1;

        for (int y = 0; y < piHeight; y++)
        {
            int liRow = y * piWidth;

            for (int x = 0; x < piWidth; x++)
            {
                if (pOPixels[liRow + x].a < 128)
                    continue;

                liCount++;
                lfSumX += x + 0.5f;
                lfSumY += y + 0.5f;

                if (x < liMinX) liMinX = x;
                if (x > liMaxX) liMaxX = x;
                if (y < liMinY) liMinY = y;
                if (y > liMaxY) liMaxY = y;
            }
        }

        if (liCount == 0)
            return null;

        float lfCx = lfSumX / liCount;
        float lfCy = lfSumY / liCount;

        // Compute principal axis (dominant eigenvector of 2x2 covariance matrix) in sprite UV space.
        float lfSxx = 0f;
        float lfSyy = 0f;
        float lfSxy = 0f;

        for (int y = liMinY; y <= liMaxY; y++)
        {
            int liRow = y * piWidth;

            for (int x = liMinX; x <= liMaxX; x++)
            {
                if (pOPixels[liRow + x].a < 128)
                    continue;

                float lfDx = (x + 0.5f) - lfCx;
                float lfDy = (y + 0.5f) - lfCy;
                lfSxx += lfDx * lfDx;
                lfSyy += lfDy * lfDy;
                lfSxy += lfDx * lfDy;
            }
        }

        float lfAngle = 0.5f * Mathf.Atan2(2f * lfSxy, lfSxx - lfSyy);
        Vector2 lOAxisU = new Vector2(Mathf.Cos(lfAngle), Mathf.Sin(lfAngle));

        // Orient principal axis so the tip/top points upward in the sprite (handle is always at the lower end).
        if (lOAxisU.y < -0.15f || (Mathf.Abs(lOAxisU.y) <= 0.15f && lOAxisU.x < 0f))
            lOAxisU = -lOAxisU;

        Vector2 lOAxisV = new Vector2(-lOAxisU.y, lOAxisU.x);

        // Project opaque pixels onto the chosen basis to find exact span and grip anchor.
        float lfMinU = float.MaxValue;
        float lfMaxU = float.MinValue;
        float lfMinV = float.MaxValue;
        float lfMaxV = float.MinValue;

        for (int y = liMinY; y <= liMaxY; y++)
        {
            int liRow = y * piWidth;

            for (int x = liMinX; x <= liMaxX; x++)
            {
                if (pOPixels[liRow + x].a < 128)
                    continue;

                float lfDx = (x + 0.5f) - lfCx;
                float lfDy = (y + 0.5f) - lfCy;
                float lfU = (lfDx * lOAxisU.x) + (lfDy * lOAxisU.y);
                float lfV = (lfDx * lOAxisV.x) + (lfDy * lOAxisV.y);

                if (lfU < lfMinU) lfMinU = lfU;
                if (lfU > lfMaxU) lfMaxU = lfU;
                if (lfV < lfMinV) lfMinV = lfV;
                if (lfV > lfMaxV) lfMaxV = lfV;
            }
        }

        float lfSpanU = Mathf.Max(1f, (lfMaxU - lfMinU) + 1f);
        float lfSpanV = Mathf.Max(1f, (lfMaxV - lfMinV) + 1f);

        // For shields, preserve unrotated sprite axes so heraldry/crests stay upright.
        if (peArchetype == ArchetypeEnum.Shield)
        {
            lOAxisU = Vector2.up;
            lOAxisV = Vector2.right;
            lfSpanU = Mathf.Max(1f, (liMaxY - liMinY) + 1);
            lfSpanV = Mathf.Max(1f, (liMaxX - liMinX) + 1);
            lfMinU = liMinY - lfCy;
            lfMaxU = (liMaxY + 1) - lfCy;
            lfMinV = liMinX - lfCx;
            lfMaxV = (liMaxX + 1) - lfCx;
        }

        float lfVoxelSize = pfTargetLengthMeters / Mathf.Max(lfSpanU, 4f);
        float lfHalfThick = lfVoxelSize * (peArchetype == ArchetypeEnum.Shield ? 0.65f : 0.55f);

        // Determine grip anchor in (U, V) sprite-basis coordinates.
        float lfGripU;
        float lfGripV = (lfMinV + lfMaxV) * 0.5f;

        switch (peArchetype)
        {
            case ArchetypeEnum.Bow:
            case ArchetypeEnum.Shield:
                lfGripU = (lfMinU + lfMaxU) * 0.5f;
                break;
            case ArchetypeEnum.Crossbow:
                lfGripU = lfMinU + ((lfMaxU - lfMinU) * 0.24f);
                break;
            case ArchetypeEnum.Sling:
                lfGripU = lfMinU + ((lfMaxU - lfMinU) * 0.25f);
                break;
            default:
                // Melee hilt sits ~18% from the pommel end so the pommel peeks out below the fist.
                lfGripU = lfMinU + ((lfMaxU - lfMinU) * 0.18f);
                break;
        }

        // For bows, make sure the curved belly bows toward +Z (forward) and string lies on -Z (toward player).
        if (peArchetype == ArchetypeEnum.Bow)
        {
            float lfVMean = 0f;
            float lfVEnds = 0f;
            int liEndCount = 0;

            for (int y = liMinY; y <= liMaxY; y++)
            {
                int liRow = y * piWidth;

                for (int x = liMinX; x <= liMaxX; x++)
                {
                    if (pOPixels[liRow + x].a < 128)
                        continue;

                    float lfDx = (x + 0.5f) - lfCx;
                    float lfDy = (y + 0.5f) - lfCy;
                    float lfU = (lfDx * lOAxisU.x) + (lfDy * lOAxisU.y);
                    float lfV = (lfDx * lOAxisV.x) + (lfDy * lOAxisV.y);
                    lfVMean += lfV;

                    if (lfU < lfMinU + (lfSpanU * 0.22f) || lfU > lfMaxU - (lfSpanU * 0.22f))
                    {
                        lfVEnds += lfV;
                        liEndCount++;
                    }
                }
            }

            lfVMean /= liCount;
            lfVEnds = liEndCount > 0 ? lfVEnds / liEndCount : lfVMean;

            // If bow tips sit at +V relative to the middle belly, flip V so the belly faces +Z (forward).
            if (lfVEnds > lfVMean)
            {
                lOAxisV = -lOAxisV;
                lfGripV = -lfGripV;
            }
        }

        // Build transform mapping sprite pixel coordinates (px, py, pz) -> canonical 3D grip space (meters).
        // Each pixel square in sprite space becomes a 3D box extruded along the sprite normal.
        Vector3 lOUnitX; // world-meter vector for +1 sprite pixel along X
        Vector3 lOUnitY; // world-meter vector for +1 sprite pixel along Y
        Vector3 lOUnitZ; // world-meter vector for extrusion (+1 = +lfHalfThick)
        Vector3 lOOriginOffset;

        fBuildBasis(
            peArchetype,
            lOAxisU, lOAxisV,
            lfCx, lfCy, lfGripU, lfGripV,
            lfVoxelSize, lfHalfThick,
            out lOUnitX, out lOUnitY, out lOUnitZ, out lOOriginOffset);

        Vector3 lONormPosX = lOUnitX.normalized;
        Vector3 lONormNegX = -lONormPosX;
        Vector3 lONormPosY = lOUnitY.normalized;
        Vector3 lONormNegY = -lONormPosY;
        Vector3 lONormPosZ = lOUnitZ.normalized;
        Vector3 lONormNegZ = -lONormPosZ;

        List<Vector3> lOVerts = new List<Vector3>(liCount * 16);
        List<Vector3> lONorms = new List<Vector3>(liCount * 16);
        List<Vector2> lOUvs = new List<Vector2>(liCount * 16);
        List<Color32> lOCols = new List<Color32>(liCount * 16);
        List<int> lOTris = new List<int>(liCount * 24);

        for (int y = liMinY; y <= liMaxY; y++)
        {
            int liRow = y * piWidth;

            for (int x = liMinX; x <= liMaxX; x++)
            {
                Color32 lOC = pOPixels[liRow + x];

                if (lOC.a < 128)
                    continue;

                Vector3 lOP000 = lOOriginOffset + (lOUnitX * x) + (lOUnitY * y) - lOUnitZ;
                Vector3 lOP100 = lOP000 + lOUnitX;
                Vector3 lOP110 = lOP100 + lOUnitY;
                Vector3 lOP010 = lOP000 + lOUnitY;

                Vector3 lOP001 = lOP000 + (lOUnitZ * 2f);
                Vector3 lOP101 = lOP100 + (lOUnitZ * 2f);
                Vector3 lOP111 = lOP110 + (lOUnitZ * 2f);
                Vector3 lOP011 = lOP010 + (lOUnitZ * 2f);

                Color32 lOFront = lOC;
                Color32 lOBack = fShade(lOC, 0.94f);
                Color32 lOSideTop = fShade(lOC, 0.92f);
                Color32 lOSideLR = fShade(lOC, 0.84f);
                Color32 lOSideBot = fShade(lOC, 0.78f);

                // Front (+Z) and Back (-Z) faces of the voxel slice.
                fAddQuad(lOVerts, lONorms, lOUvs, lOCols, lOTris, lOP001, lOP101, lOP111, lOP011, lONormPosZ, lOFront);
                fAddQuad(lOVerts, lONorms, lOUvs, lOCols, lOTris, lOP000, lOP010, lOP110, lOP100, lONormNegZ, lOBack);

                // Exposed side faces only (hidden-face culling between opaque neighbors).
                if (!fIsOpaque(pOPixels, piWidth, piHeight, x - 1, y))
                    fAddQuad(lOVerts, lONorms, lOUvs, lOCols, lOTris, lOP000, lOP001, lOP011, lOP010, lONormNegX, lOSideLR);

                if (!fIsOpaque(pOPixels, piWidth, piHeight, x + 1, y))
                    fAddQuad(lOVerts, lONorms, lOUvs, lOCols, lOTris, lOP100, lOP110, lOP111, lOP101, lONormPosX, lOSideLR);

                if (!fIsOpaque(pOPixels, piWidth, piHeight, x, y + 1))
                    fAddQuad(lOVerts, lONorms, lOUvs, lOCols, lOTris, lOP010, lOP011, lOP111, lOP110, lONormPosY, lOSideTop);

                if (!fIsOpaque(pOPixels, piWidth, piHeight, x, y - 1))
                    fAddQuad(lOVerts, lONorms, lOUvs, lOCols, lOTris, lOP000, lOP100, lOP101, lOP001, lONormNegY, lOSideBot);
            }
        }

        if (lOVerts.Count == 0)
            return null;

        Mesh lOMesh = new Mesh();
        lOMesh.name = "UWVrVoxelWeapon_" + piObjectId.ToString("X2");
        lOMesh.SetVertices(lOVerts);
        lOMesh.SetNormals(lONorms);
        lOMesh.SetUVs(0, lOUvs);
        lOMesh.SetColors(lOCols);
        lOMesh.SetTriangles(lOTris, 0);
        lOMesh.RecalculateBounds();
        return lOMesh;
    }

    private static void fBuildBasis(
        ArchetypeEnum peArchetype,
        Vector2 pOAxisU,
        Vector2 pOAxisV,
        float pfCx,
        float pfCy,
        float pfGripU,
        float pfGripV,
        float pfVoxelSize,
        float pfHalfThick,
        out Vector3 pOUnitX,
        out Vector3 pOUnitY,
        out Vector3 pOUnitZ,
        out Vector3 pOOriginOffset)
    {
        // Map (u, v, thickness) to canonical 3D vectors (U3, V3, T3):
        //   Melee / Sling:    U -> +Z (blade forward), V -> +Y (edge up),     T -> +X (blade thickness)
        //   Crossbow:         U -> +Z (barrel forward), V -> +X (prod width), T -> +Y (stock thickness)
        //   Bow:              U -> +Y (stave vertical), V -> +Z (belly fwd),  T -> +X (limb thickness)
        //   Shield:           U -> +Y (height),         V -> +X (width),      T -> +Z (shield depth)
        Vector3 lOU3;
        Vector3 lOV3;
        Vector3 lOT3;

        switch (peArchetype)
        {
            case ArchetypeEnum.Bow:
                lOU3 = Vector3.up * pfVoxelSize;
                lOV3 = Vector3.forward * pfVoxelSize;
                lOT3 = Vector3.right * pfHalfThick;
                break;

            case ArchetypeEnum.Crossbow:
                lOU3 = Vector3.forward * pfVoxelSize;
                lOV3 = Vector3.right * pfVoxelSize;
                lOT3 = Vector3.up * pfHalfThick;
                break;

            case ArchetypeEnum.Shield:
                lOU3 = Vector3.up * pfVoxelSize;
                lOV3 = Vector3.right * pfVoxelSize;
                lOT3 = Vector3.forward * pfHalfThick;
                break;

            default: // Melee & Sling
                lOU3 = Vector3.forward * pfVoxelSize;
                lOV3 = Vector3.up * pfVoxelSize;
                lOT3 = Vector3.right * pfHalfThick;
                break;
        }

        // Since u = (x - cx)*U.x + (y - cy)*U.y and v = (x - cx)*V.x + (y - cy)*V.y:
        //   point(x, y) = (u - gripU)*U3 + (v - gripV)*V3
        //               = originOffset + x*(U.x*U3 + V.x*V3) + y*(U.y*U3 + V.y*V3)
        pOUnitX = (pOAxisU.x * lOU3) + (pOAxisV.x * lOV3);
        pOUnitY = (pOAxisU.y * lOU3) + (pOAxisV.y * lOV3);
        pOUnitZ = lOT3;

        pOOriginOffset = -(pfCx * pOUnitX) - (pfCy * pOUnitY) - (pfGripU * lOU3) - (pfGripV * lOV3);
    }

    private static bool fIsOpaque(Color32[] pOPixels, int piWidth, int piHeight, int piX, int piY)
    {
        if (piX < 0 || piX >= piWidth || piY < 0 || piY >= piHeight)
            return false;

        return pOPixels[(piY * piWidth) + piX].a >= 128;
    }

    private static Color32 fShade(Color32 pOC, float pfFactor)
    {
        return new Color32(
            (byte)Mathf.Clamp(Mathf.RoundToInt(pOC.r * pfFactor), 0, 255),
            (byte)Mathf.Clamp(Mathf.RoundToInt(pOC.g * pfFactor), 0, 255),
            (byte)Mathf.Clamp(Mathf.RoundToInt(pOC.b * pfFactor), 0, 255),
            pOC.a);
    }

    private static void fAddQuad(
        List<Vector3> pOVerts,
        List<Vector3> pONorms,
        List<Vector2> pOUvs,
        List<Color32> pOCols,
        List<int> pOTris,
        Vector3 pOA,
        Vector3 pOB,
        Vector3 pOC,
        Vector3 pOD,
        Vector3 pONormal,
        Color32 pOColor)
    {
        int liBase = pOVerts.Count;

        pOVerts.Add(pOA);
        pOVerts.Add(pOB);
        pOVerts.Add(pOC);
        pOVerts.Add(pOD);

        pONorms.Add(pONormal);
        pONorms.Add(pONormal);
        pONorms.Add(pONormal);
        pONorms.Add(pONormal);

        pOUvs.Add(Vector2.zero);
        pOUvs.Add(Vector2.up);
        pOUvs.Add(Vector2.one);
        pOUvs.Add(Vector2.right);

        pOCols.Add(pOColor);
        pOCols.Add(pOColor);
        pOCols.Add(pOColor);
        pOCols.Add(pOColor);

        // Enforce outward-facing clockwise winding in Unity's left-handed space regardless of basis mirroring.
        bool lbFlip = Vector3.Dot(Vector3.Cross(pOB - pOA, pOC - pOA), pONormal) < 0f;

        if (lbFlip)
        {
            pOTris.Add(liBase);
            pOTris.Add(liBase + 2);
            pOTris.Add(liBase + 1);
            pOTris.Add(liBase);
            pOTris.Add(liBase + 3);
            pOTris.Add(liBase + 2);
        }
        else
        {
            pOTris.Add(liBase);
            pOTris.Add(liBase + 1);
            pOTris.Add(liBase + 2);
            pOTris.Add(liBase);
            pOTris.Add(liBase + 2);
            pOTris.Add(liBase + 3);
        }
    }
}
