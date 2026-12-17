#ifndef UW_STEREO_COMPAT_INCLUDED
#define UW_STEREO_COMPAT_INCLUDED

// On Meta Quest / Android Vulkan Multiview (UNITY_STEREO_MULTIVIEW_ENABLED), Unity's
// UnityInstancing.hlsl passes the eye index from vertex to fragment as a perspective-interpolated
// float (BLENDWEIGHT0) and casts it with `(uint) input.stereoTargetEyeIndexAsBlendIdx0`.
// On Qualcomm Adreno GPUs, barycentric interpolation of 1.0f across a triangle frequently yields
// 0.99999994f, which `(uint)` truncates to 0 (left eye) — causing right-eye fragments to compute
// SV_Depth (UWOwnTile), rock/deck clipping, texture-array slices, and Forward+ light clusters
// using left-eye matrices and disappear or clip partially in the right eye.
// Adding 0.5 before casting to uint guarantees exact 0/1 eye selection for every pixel.
#if defined(UNITY_STEREO_MULTIVIEW_ENABLED) && !defined(SHADER_STAGE_VERTEX)
    #define UW_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input) \
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input); \
        unity_StereoEyeIndex = (uint)((input).stereoTargetEyeIndexAsBlendIdx0 + 0.5)
#else
    #define UW_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input) \
        UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input)
#endif

// Midpoint between left and right stereo eyes for discrete tile/row classification in UWOwnTile
// and UWPainterOrder, so both eyes always agree on tile boundaries and sprite sort order even when
// the player's head straddles a tile border.
float3 UWStereoHeadPos()
{
    #if defined(USING_STEREO_MATRICES)
    return 0.5 * (unity_StereoWorldSpaceCameraPos[0] + unity_StereoWorldSpaceCameraPos[1]);
    #else
    return _WorldSpaceCameraPos;
    #endif
}

#endif
