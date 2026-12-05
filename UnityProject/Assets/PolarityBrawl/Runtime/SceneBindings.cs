using System;
using System.Collections.Generic;
using PolarityBrawl.Authoring;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    public sealed class SceneBindings : MonoBehaviour
    {
        public Camera gameplayCamera;
        public Light sun;
        public VisualThemeAsset visualTheme;
        public Transform playerScaleReference;
        public Transform ferrisWheelLandmark;
        public List<Transform> districtRoots = new List<Transform>();
        public List<GameObject> presentationObjects = new List<GameObject>();

        public void ValidateOrThrow()
        {
            if (gameplayCamera == null) throw new InvalidOperationException("SceneBindings.gameplayCamera is missing.");
            if (sun == null) throw new InvalidOperationException("SceneBindings.sun is missing.");
            if (visualTheme == null) throw new InvalidOperationException("SceneBindings.visualTheme is missing.");
            if (playerScaleReference == null) throw new InvalidOperationException("SceneBindings.playerScaleReference is missing.");
            if (districtRoots == null || districtRoots.Count != 9) throw new InvalidOperationException("SceneBindings requires exactly nine district roots.");
            for (var i = 0; i < districtRoots.Count; i++)
                if (districtRoots[i] == null) throw new InvalidOperationException($"SceneBindings district root {i} is missing.");
        }
    }

}
