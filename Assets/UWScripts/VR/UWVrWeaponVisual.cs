using UnityEngine;
using UWDataImport;
using UWDataImport.UWData;

/// <summary>
/// Renders equipped weapons (melee 0x00-0x0E, ranged launchers 0x18/0x19/0x1A/0x1F) on the dominant
/// VR hand and equipped shields (0x3B-0x3F) on the off-hand as 3D voxel meshes extruded at runtime
/// from the original OBJECTS.GR sprites.
///
/// Drives smooth 3D draw/sheathe, wind-up, charge, and swing animations directly from Underworld I's
/// UWWeaponSwing and Underworld II's UWAttackUw2 / UWGameScreenUw2 combat state machines, updating
/// UWVrHandVisual's finger grip pose and controller-local animation offset every frame before LateUpdate.
/// </summary>
public sealed class UWVrWeaponVisual : MonoBehaviour
{
    private enum VisualPhaseEnum
    {
        Sheathed,
        Ready,
        Windup,
        Charging,
        Releasing
    }

    private struct CombatSnapshot
    {
        public DataImport Data;
        public bool IsWorldRunning;
        public bool IsCombatVisible;
        public bool IsLeftHanded;
        public int MainHandId;
        public int OffHandId;
        public float ReadyAmount;
        public VisualPhaseEnum Phase;
        public AttackTypes AttackKind;
        public float Charge;
        public bool IsRanged;
        public bool IsRangedReady;
    }

    private const string VoxelObjectName = "VRVoxelEquipment";

    private bool mbIsLeftHand;
    private Shader mOShaderOverride;
    private UWVrHandVisual mOHandVisual;

    private GameObject mOVoxelGo;
    private MeshFilter mOMeshFilter;
    private MeshRenderer mOMeshRenderer;
    private Material mOVoxelMaterial;

    private int miShownObjectId = -1;
    private int miShownColourVersion = -1;
    private bool mbShownUw2;
    private bool mbShownAsShield;

    // Smoothed 3D animation state (controller-local meters / degrees).
    private float mfReadyBlend;
    private float mfWindupBlend;
    private float mfSwingElapsed;
    private bool mbWasReleasing;
    private bool mbWasWindupDone;
    private bool mbWasFullCharge;
    private AttackTypes meActiveSwingKind = AttackTypes.Slash;
    private Vector3 mOCurPosOffset;
    private Quaternion mOCurRotOffset = Quaternion.identity;

    private const float SwingDurationSeconds = 0.28f;

    public void Configure(bool pbLeft, UWVrHandVisual pOHandVisual, Shader pOHandShader = null)
    {
        mbIsLeftHand = pbLeft;
        mOHandVisual = pOHandVisual;

        if (pOHandShader != null)
            mOShaderOverride = pOHandShader;

        fEnsureVoxelObject();
    }

    private void OnDisable()
    {
        fResetHandState();
        fSetMeshVisible(false);
    }

    private void OnDestroy()
    {
        fResetHandState();

        if (mOVoxelGo != null)
        {
            Destroy(mOVoxelGo);
            mOVoxelGo = null;
        }

        if (mOVoxelMaterial != null)
        {
            Destroy(mOVoxelMaterial);
            mOVoxelMaterial = null;
        }
    }

    private void Update()
    {
        if (!Application.isPlaying)
            return;

        if (mOHandVisual == null)
            mOHandVisual = GetComponent<UWVrHandVisual>();

        if (mOHandVisual == null)
            return;

        CombatSnapshot lOSnap = fReadCombatSnapshot();

        if (!lOSnap.IsWorldRunning || !lOSnap.IsCombatVisible)
        {
            fUpdateSheathed();
            return;
        }

        bool lbThisIsWeaponHand = lOSnap.IsLeftHanded == mbIsLeftHand;

        if (lbThisIsWeaponHand)
            fUpdateWeaponHand(lOSnap);
        else
            fUpdateOffHand(lOSnap);
    }

    private void fUpdateSheathed()
    {
        float lfDt = Mathf.Min(Time.deltaTime, 0.1f);
        mfReadyBlend = Mathf.MoveTowards(mfReadyBlend, 0f, lfDt * 4.5f);
        mfWindupBlend = Mathf.MoveTowards(mfWindupBlend, 0f, lfDt * 8f);
        mbWasReleasing = false;
        mbWasWindupDone = false;
        mbWasFullCharge = false;

        mOCurPosOffset = Vector3.Lerp(mOCurPosOffset, Vector3.zero, 1f - Mathf.Exp(-14f * lfDt));
        mOCurRotOffset = Quaternion.Slerp(mOCurRotOffset, Quaternion.identity, 1f - Mathf.Exp(-14f * lfDt));

        mOHandVisual.SetPoseOverride(UWVrHandVisual.HandPoseOverride.None);
        mOHandVisual.SetCombatAnimationOffset(mOCurPosOffset, mOCurRotOffset);

        if (mfReadyBlend <= 0.02f)
            fSetMeshVisible(false);
        else if (mOVoxelGo != null)
            mOVoxelGo.transform.localScale = Vector3.one * Mathf.SmoothStep(0f, 1f, mfReadyBlend);
    }

    private void fUpdateWeaponHand(CombatSnapshot pOSnap)
    {
        float lfDt = Mathf.Min(Time.deltaTime, 0.1f);
        bool lbHasEquip = fIsVisibleWeaponId(pOSnap.MainHandId);
        bool lbUnarmed = !lbHasEquip;

        // Smooth draw/sheathe raise.
        float lfTargetReady = Mathf.Clamp01(pOSnap.ReadyAmount);
        mfReadyBlend = Mathf.Lerp(mfReadyBlend, lfTargetReady, 1f - Mathf.Exp(-14f * lfDt));

        // Finger grip pose: weapon grip for held items, tight fist for unarmed combat.
        mOHandVisual.SetPoseOverride(lbUnarmed
            ? UWVrHandVisual.HandPoseOverride.UnarmedFist
            : UWVrHandVisual.HandPoseOverride.WeaponGrip);

        // Update 3D voxel mesh when equipped weapon changes (or hide when unarmed).
        if (lbHasEquip && pOSnap.Data != null)
        {
            fSyncVoxelMesh(pOSnap.Data, pOSnap.MainHandId, false);
            fSetMeshVisible(mfReadyBlend > 0.02f);

            if (mOVoxelGo != null)
                mOVoxelGo.transform.localScale = Vector3.one * Mathf.SmoothStep(0.15f, 1f, mfReadyBlend);
        }
        else
        {
            fSetMeshVisible(false);
        }

        // Haptic cues when wind-up finishes (ready to strike/fire) and when melee charge hits 100%.
        bool lbWindupDoneNow = pOSnap.Phase == VisualPhaseEnum.Charging || pOSnap.IsRangedReady;

        if (lbWindupDoneNow && !mbWasWindupDone)
            UWVrMode.SendHaptic(mbIsLeftHand, 0.18f, 0.04f);

        mbWasWindupDone = lbWindupDoneNow;

        bool lbFullChargeNow = pOSnap.Phase == VisualPhaseEnum.Charging && !pOSnap.IsRanged && pOSnap.Charge >= 0.99f;

        if (lbFullChargeNow && !mbWasFullCharge)
            UWVrMode.SendHaptic(mbIsLeftHand, 0.30f, 0.06f);

        mbWasFullCharge = lbFullChargeNow;

        // Track swing release transition for crisp 3D strike arc.
        bool lbReleasingNow = pOSnap.Phase == VisualPhaseEnum.Releasing;

        if (lbReleasingNow && !mbWasReleasing)
        {
            mfSwingElapsed = 0f;
            meActiveSwingKind = pOSnap.AttackKind == AttackTypes.Ready ? AttackTypes.Slash : pOSnap.AttackKind;
        }
        else if (pOSnap.Phase == VisualPhaseEnum.Windup || pOSnap.Phase == VisualPhaseEnum.Charging)
        {
            if (pOSnap.AttackKind != AttackTypes.Ready)
                meActiveSwingKind = pOSnap.AttackKind;
        }

        mbWasReleasing = lbReleasingNow;

        if (lbReleasingNow)
            mfSwingElapsed += lfDt;

        // Compute target hand+weapon combat pose offset (in controller-local meters / degrees).
        float lfSide = mbIsLeftHand ? -1f : 1f;
        Vector3 lOTargetPos = Vector3.zero;
        Quaternion lOTargetRot = Quaternion.identity;

        // Subtle draw-up offset while raising/sheathing.
        lOTargetPos.y -= (1f - mfReadyBlend) * 0.12f;

        if (pOSnap.IsRanged)
        {
            // Ranged stance: steady slight raise while winding up and holding aim.
            float lfAim = pOSnap.Phase == VisualPhaseEnum.Windup ? 0.55f
                : (pOSnap.Phase == VisualPhaseEnum.Charging || pOSnap.IsRangedReady ? 1f : 0f);
            mfWindupBlend = Mathf.Lerp(mfWindupBlend, lfAim, 1f - Mathf.Exp(-12f * lfDt));
            lOTargetPos += new Vector3(0f, 0.025f * mfWindupBlend, -0.025f * mfWindupBlend);
            lOTargetRot = Quaternion.Euler(-4f * mfWindupBlend, 0f, 0f);
        }
        else if (lbReleasingNow)
        {
            // Strike follow-through arc (peaks cleanly around 45% of swing, matching connect frame).
            float lfT = Mathf.Clamp01(mfSwingElapsed / SwingDurationSeconds);
            float lfStrikeCurve = lfT < 0.45f
                ? Mathf.Sin((lfT / 0.45f) * Mathf.PI * 0.5f)
                : Mathf.Cos(((lfT - 0.45f) / 0.55f) * Mathf.PI * 0.5f);

            fComputeStrikeArc(meActiveSwingKind, lbUnarmed, lfSide, lfStrikeCurve, out Vector3 lOArcPos, out Quaternion lOArcRot);
            lOTargetPos += lOArcPos;
            lOTargetRot = lOArcRot;
            mfWindupBlend = 0f;
        }
        else if (pOSnap.Phase == VisualPhaseEnum.Windup || pOSnap.Phase == VisualPhaseEnum.Charging)
        {
            float lfGoal = pOSnap.Phase == VisualPhaseEnum.Charging ? 1f : 0.65f;
            mfWindupBlend = Mathf.Lerp(mfWindupBlend, lfGoal, 1f - Mathf.Exp(-10f * lfDt));

            fComputeWindupPose(meActiveSwingKind, lbUnarmed, lfSide, mfWindupBlend, pOSnap.Charge, out Vector3 lOWindPos, out Quaternion lOWindRot);
            lOTargetPos += lOWindPos;
            lOTargetRot = lOWindRot;
        }
        else
        {
            mfWindupBlend = Mathf.Lerp(mfWindupBlend, 0f, 1f - Mathf.Exp(-12f * lfDt));

            if (mfWindupBlend > 0.01f)
            {
                fComputeWindupPose(meActiveSwingKind, lbUnarmed, lfSide, mfWindupBlend, 0f, out Vector3 lOWindPos, out Quaternion lOWindRot);
                lOTargetPos += lOWindPos;
                lOTargetRot = lOWindRot;
            }
        }

        float lfSmooth = lbReleasingNow ? 28f : 14f;
        float lfAlpha = 1f - Mathf.Exp(-lfSmooth * lfDt);
        mOCurPosOffset = Vector3.Lerp(mOCurPosOffset, lOTargetPos, lfAlpha);
        mOCurRotOffset = Quaternion.Slerp(mOCurRotOffset, lOTargetRot, lfAlpha);

        mOHandVisual.SetCombatAnimationOffset(mOCurPosOffset, mOCurRotOffset);
    }

    private void fUpdateOffHand(CombatSnapshot pOSnap)
    {
        float lfDt = Mathf.Min(Time.deltaTime, 0.1f);
        bool lbHasShield = UWPlayerCritterRow.IsShield(pOSnap.OffHandId);

        if (lbHasShield && pOSnap.Data != null)
        {
            mfReadyBlend = Mathf.Lerp(mfReadyBlend, Mathf.Clamp01(pOSnap.ReadyAmount), 1f - Mathf.Exp(-12f * lfDt));
            fSyncVoxelMesh(pOSnap.Data, pOSnap.OffHandId, true);
            fSetMeshVisible(mfReadyBlend > 0.02f);

            if (mOVoxelGo != null)
                mOVoxelGo.transform.localScale = Vector3.one * Mathf.SmoothStep(0.15f, 1f, mfReadyBlend);

            mOHandVisual.SetPoseOverride(UWVrHandVisual.HandPoseOverride.ShieldHold);
        }
        else
        {
            mfReadyBlend = Mathf.MoveTowards(mfReadyBlend, 0f, lfDt * 5f);
            fSetMeshVisible(false);
            mOHandVisual.SetPoseOverride(UWVrHandVisual.HandPoseOverride.None);
        }

        mOCurPosOffset = Vector3.Lerp(mOCurPosOffset, Vector3.zero, 1f - Mathf.Exp(-14f * lfDt));
        mOCurRotOffset = Quaternion.Slerp(mOCurRotOffset, Quaternion.identity, 1f - Mathf.Exp(-14f * lfDt));
        mOHandVisual.SetCombatAnimationOffset(mOCurPosOffset, mOCurRotOffset);
    }

    private static void fComputeWindupPose(
        AttackTypes peKind,
        bool pbUnarmed,
        float pfSide,
        float pfWindup,
        float pfCharge,
        out Vector3 pOPos,
        out Quaternion pORot)
    {
        // Subtle tension tremor near full charge (diegetic cue matching the green Power Gem).
        float lfTremor = pfCharge > 0.55f ? (pfCharge - 0.55f) * 0.006f : 0f;
        Vector3 lOJitter = lfTremor > 0f
            ? new Vector3(
                Mathf.Sin(Time.unscaledTime * 52f) * lfTremor,
                Mathf.Cos(Time.unscaledTime * 61f) * lfTremor,
                0f)
            : Vector3.zero;

        if (pbUnarmed)
        {
            // Pull fist back toward shoulder/chest ready to punch.
            pOPos = new Vector3(0.02f * pfSide * pfWindup, -0.01f * pfWindup, -0.09f * pfWindup) + lOJitter;
            pORot = Quaternion.Euler(-12f * pfWindup, 10f * pfSide * pfWindup, 0f);
            return;
        }

        switch (peKind)
        {
            case AttackTypes.Hack:
                // Overhead Bash: raise hand high and tilt blade back behind head.
                pOPos = new Vector3(0.02f * pfSide * pfWindup, 0.11f * pfWindup, -0.07f * pfWindup) + lOJitter;
                pORot = Quaternion.Euler(-62f * pfWindup, 6f * pfSide * pfWindup, -8f * pfSide * pfWindup);
                break;

            case AttackTypes.Stab:
                // Thrust: pull back tightly along forearm axis, leveled straight ahead.
                pOPos = new Vector3(0.01f * pfSide * pfWindup, -0.02f * pfWindup, -0.11f * pfWindup) + lOJitter;
                pORot = Quaternion.Euler(14f * pfWindup, 0f, 0f);
                break;

            default: // Slash
                // Horizontal Slash: draw hand outward to dominant side and cock wrist back.
                pOPos = new Vector3(0.10f * pfSide * pfWindup, 0.02f * pfWindup, -0.06f * pfWindup) + lOJitter;
                pORot = Quaternion.Euler(-8f * pfWindup, 62f * pfSide * pfWindup, -52f * pfSide * pfWindup);
                break;
        }
    }

    private static void fComputeStrikeArc(
        AttackTypes peKind,
        bool pbUnarmed,
        float pfSide,
        float pfArc,
        out Vector3 pOPos,
        out Quaternion pORot)
    {
        if (pbUnarmed)
        {
            // Forward jab/punch along +Z.
            pOPos = new Vector3(-0.02f * pfSide * pfArc, 0.01f * pfArc, 0.15f * pfArc);
            pORot = Quaternion.Euler(8f * pfArc, -10f * pfSide * pfArc, 0f);
            return;
        }

        switch (peKind)
        {
            case AttackTypes.Hack:
                // Overhead chop snapping downward and forward.
                pOPos = new Vector3(-0.02f * pfSide * pfArc, -0.07f * pfArc, 0.12f * pfArc);
                pORot = Quaternion.Euler(68f * pfArc, -6f * pfSide * pfArc, 10f * pfSide * pfArc);
                break;

            case AttackTypes.Stab:
                // Crisp forward lunge thrust.
                pOPos = new Vector3(0f, -0.01f * pfArc, 0.18f * pfArc);
                pORot = Quaternion.Euler(18f * pfArc, 0f, 0f);
                break;

            default: // Slash
                // Sweeping horizontal slash across center.
                pOPos = new Vector3(-0.14f * pfSide * pfArc, -0.02f * pfArc, 0.11f * pfArc);
                pORot = Quaternion.Euler(14f * pfArc, -76f * pfSide * pfArc, 48f * pfSide * pfArc);
                break;
        }
    }

    private static bool fIsVisibleWeaponId(int piObjectId)
    {
        // Holdable melee weapons (0x00..0x0E; 0x0F is the bare fist) or the 4 ranged launchers.
        if (piObjectId >= 0 && piObjectId < UWCombat.FistObjectId)
            return true;

        return piObjectId == 0x18 || piObjectId == 0x19 || piObjectId == 0x1A || piObjectId == 0x1F;
    }

    private static CombatSnapshot fReadCombatSnapshot()
    {
        CombatSnapshot lOSnap = new CombatSnapshot
        {
            MainHandId = -1,
            OffHandId = -1,
            AttackKind = AttackTypes.Slash,
            Phase = VisualPhaseEnum.Sheathed
        };

        if (!UWGameRun.IsWorldRunning)
            return lOSnap;

        lOSnap.IsWorldRunning = true;
        lOSnap.Data = UWScene.LevelLoader != null ? UWScene.LevelLoader.UWDataImporter : null;

        if (UWGameRun.IsSecondGame)
        {
            UWGameScreenUw2 lOScreen = UWGameScreenUw2.Current;
            UWAttackUw2 lOAttack = UWAttackUw2.Current;
            UWInventoryModel lOUw2Inv = UWSessionControllerUw2.Current.Inventory;

            if (lOScreen == null || lOUw2Inv == null)
                return lOSnap;

            lOSnap.IsLeftHanded = lOUw2Inv.IsLeftHanded;
            UWArmorItemMap.BodySlot leUw2OffSlot = lOSnap.IsLeftHanded
                ? UWArmorItemMap.BodySlot.RightHandSlot
                : UWArmorItemMap.BodySlot.LeftHandSlot;
            UWObject lOMain = lOUw2Inv.GetEquipped(lOUw2Inv.MainHandSlot);
            UWObject lOOff = lOUw2Inv.GetEquipped(leUw2OffSlot);
            lOSnap.MainHandId = lOMain != null ? lOMain.ID : UWCombat.FistObjectId;
            lOSnap.OffHandId = lOOff != null ? lOOff.ID : -1;

            bool lbFight = UWSessionPlayer.Current != null && UWSessionPlayer.Current.IsWeaponDrawn
                && !UWConversationScreenUw2.IsOpen;
            lOSnap.IsCombatVisible = lbFight || lOScreen.IsSwinging;
            lOSnap.ReadyAmount = lOScreen.IsWeaponReady || lOScreen.IsSwinging ? 1f : (lbFight ? 0.5f : 0f);
            lOSnap.IsRanged = lOSnap.MainHandId == 0x18 || lOSnap.MainHandId == 0x19
                || lOSnap.MainHandId == 0x1A || lOSnap.MainHandId == 0x1F;

            if (lOAttack != null)
            {
                lOSnap.AttackKind = lOAttack.CurrentAttackKind;
                lOSnap.Charge = lOAttack.AttackCharge;
                lOSnap.IsRangedReady = lOAttack.IsAiming;

                if (lOAttack.IsReleasingSwing)
                    lOSnap.Phase = VisualPhaseEnum.Releasing;
                else if (lOAttack.IsChargingHold || lOAttack.IsAiming)
                    lOSnap.Phase = VisualPhaseEnum.Charging;
                else if (lOAttack.IsAttacking || lOScreen.IsSwinging)
                    lOSnap.Phase = VisualPhaseEnum.Windup;
                else if (lOSnap.IsCombatVisible)
                    lOSnap.Phase = VisualPhaseEnum.Ready;
            }
            else if (lOSnap.IsCombatVisible)
            {
                lOSnap.Phase = VisualPhaseEnum.Ready;
            }

            return lOSnap;
        }

        // Ultima Underworld I
        Interaction lOInteraction = UWScene.Interaction;
        UWCharacter lOCharacter = UWScene.Character;

        if (lOInteraction == null || lOInteraction.Inventory == null)
            return lOSnap;

        UWInventoryModel lOInv = lOInteraction.Inventory.Model;

        if (lOInv == null)
            return lOSnap;

        lOSnap.IsLeftHanded = lOInv.IsLeftHanded;
        UWArmorItemMap.BodySlot leUw1OffSlot = lOSnap.IsLeftHanded
            ? UWArmorItemMap.BodySlot.RightHandSlot
            : UWArmorItemMap.BodySlot.LeftHandSlot;
        UWObject lOUw1Main = lOInv.GetEquipped(lOInv.MainHandSlot);
        UWObject lOUw1Off = lOInv.GetEquipped(leUw1OffSlot);
        lOSnap.MainHandId = lOUw1Main != null ? lOUw1Main.ID : UWCombat.FistObjectId;
        lOSnap.OffHandId = lOUw1Off != null ? lOUw1Off.ID : -1;

        UWWeaponSwing lOSwing = lOCharacter != null && lOCharacter.Weapon != null ? lOCharacter.Weapon.Swing : null;
        bool lbUw1Combat = lOInteraction.IsCombatModeActive
            || (lOSwing != null && lOSwing.State == UWWeaponSwing.AttackStatusEnum.Seathing);

        lOSnap.IsCombatVisible = lbUw1Combat;
        lOSnap.IsRanged = lOCharacter != null && lOCharacter.Weapon != null && lOCharacter.Weapon.HasRangedWeapon;
        lOSnap.IsRangedReady = lOInteraction.IsRangedTargeting;
        lOSnap.Charge = lOInteraction.AttackCharge;

        if (lOSwing != null)
        {
            lOSnap.ReadyAmount = lOSnap.IsRanged ? (lOInteraction.IsCombatModeActive ? 1f : 0f) : lOSwing.CurrentReadyWeaponTime;
            lOSnap.AttackKind = lOSwing.AttackType;

            switch (lOSwing.State)
            {
                case UWWeaponSwing.AttackStatusEnum.PowerUp:
                    lOSnap.Phase = VisualPhaseEnum.Windup;
                    break;
                case UWWeaponSwing.AttackStatusEnum.PoweUpComplete:
                    lOSnap.Phase = VisualPhaseEnum.Charging;
                    break;
                case UWWeaponSwing.AttackStatusEnum.Release:
                    lOSnap.Phase = VisualPhaseEnum.Releasing;
                    break;
                case UWWeaponSwing.AttackStatusEnum.Ready:
                case UWWeaponSwing.AttackStatusEnum.Readying:
                case UWWeaponSwing.AttackStatusEnum.PowerDown:
                    lOSnap.Phase = VisualPhaseEnum.Ready;
                    break;
                default:
                    lOSnap.Phase = lbUw1Combat ? VisualPhaseEnum.Ready : VisualPhaseEnum.Sheathed;
                    break;
            }
        }
        else if (lbUw1Combat)
        {
            lOSnap.ReadyAmount = 1f;
            lOSnap.Phase = VisualPhaseEnum.Ready;
        }

        return lOSnap;
    }

    private void fSyncVoxelMesh(DataImport pOData, int piObjectId, bool pbShield)
    {
        fEnsureVoxelObject();

        Transform lOAnchor = pbShield ? mOHandVisual.ShieldMountAnchor : mOHandVisual.WeaponGripAnchor;

        if (lOAnchor != null && mOVoxelGo.transform.parent != lOAnchor)
        {
            mOVoxelGo.transform.SetParent(lOAnchor, false);
            mOVoxelGo.transform.localPosition = Vector3.zero;
            mOVoxelGo.transform.localRotation = Quaternion.identity;
        }

        bool lbUw2 = UWGameRun.IsSecondGame;
        int liColVer = UWColourVision.Version;

        if (miShownObjectId == piObjectId && mbShownUw2 == lbUw2 && miShownColourVersion == liColVer
            && mbShownAsShield == pbShield && mOMeshFilter.sharedMesh != null)
            return;

        Mesh lOMesh = UWVrVoxelSpriteMesh.GetOrBuild(pOData, piObjectId);
        mOMeshFilter.sharedMesh = lOMesh;
        miShownObjectId = piObjectId;
        mbShownUw2 = lbUw2;
        miShownColourVersion = liColVer;
        mbShownAsShield = pbShield;
    }

    private void fEnsureVoxelObject()
    {
        if (mOVoxelGo != null)
            return;

        mOVoxelGo = new GameObject(VoxelObjectName);
        Transform lOParent = mOHandVisual != null && mOHandVisual.WeaponGripAnchor != null
            ? mOHandVisual.WeaponGripAnchor
            : transform;
        mOVoxelGo.transform.SetParent(lOParent, false);
        mOVoxelGo.transform.localPosition = Vector3.zero;
        mOVoxelGo.transform.localRotation = Quaternion.identity;
        mOVoxelGo.transform.localScale = Vector3.one;

        mOMeshFilter = mOVoxelGo.AddComponent<MeshFilter>();
        mOMeshRenderer = mOVoxelGo.AddComponent<MeshRenderer>();
        mOMeshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mOMeshRenderer.receiveShadows = false;

        mOVoxelMaterial = fCreateVoxelMaterial();
        mOMeshRenderer.sharedMaterial = mOVoxelMaterial;
        mOVoxelGo.SetActive(false);
    }

    private Material fCreateVoxelMaterial()
    {
        Shader lOShader = mOShaderOverride;

        if (lOShader == null && UWVrMode.CurrentRig != null)
            lOShader = UWVrMode.CurrentRig.VrHandShader;

        if (lOShader == null)
            lOShader = Shader.Find("UW/VrHand");

        if (lOShader == null)
            lOShader = Shader.Find("Universal Render Pipeline/Simple Lit");

        if (lOShader == null)
            lOShader = Shader.Find("Universal Render Pipeline/Unlit");

        Material lOMat = new Material(lOShader);
        lOMat.name = mbIsLeftHand ? "UWVrVoxelWeaponMat_L" : "UWVrVoxelWeaponMat_R";
        lOMat.mainTexture = Texture2D.whiteTexture;

        if (lOMat.HasProperty("_BaseMap"))
            lOMat.SetTexture("_BaseMap", Texture2D.whiteTexture);

        if (lOMat.HasProperty("_BaseColor"))
            lOMat.SetColor("_BaseColor", Color.white);

        if (lOMat.HasProperty("_Color"))
            lOMat.SetColor("_Color", Color.white);

        return lOMat;
    }

    private void fSetMeshVisible(bool pbVisible)
    {
        if (mOVoxelGo != null && mOVoxelGo.activeSelf != pbVisible)
            mOVoxelGo.SetActive(pbVisible && mOMeshFilter != null && mOMeshFilter.sharedMesh != null);
    }

    private void fResetHandState()
    {
        if (mOHandVisual != null)
        {
            mOHandVisual.SetPoseOverride(UWVrHandVisual.HandPoseOverride.None);
            mOHandVisual.SetCombatAnimationOffset(Vector3.zero, Quaternion.identity);
        }
    }
}
