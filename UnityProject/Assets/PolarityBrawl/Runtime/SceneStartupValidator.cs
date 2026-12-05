using System;
using UnityEngine;

namespace PolarityBrawl.Runtime
{
    [DisallowMultipleComponent]
    public sealed class SceneStartupValidator : MonoBehaviour
    {
        [SerializeField] private SceneBindings bindings;

        private void Awake()
        {
            if (bindings == null)
                throw new InvalidOperationException("SceneStartupValidator has no direct SceneBindings reference.");
            bindings.ValidateOrThrow();
        }

        public void SetBindings(SceneBindings value) => bindings = value;
    }
}
