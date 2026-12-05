using System;
using UnityEngine;

namespace PolarityBrawl.Authoring
{
    [DisallowMultipleComponent]
    public sealed class CuratedSourceReceipt : MonoBehaviour
    {
        [SerializeField] private string provider;
        [SerializeField] private string sourceAssetPath;
        [SerializeField] private string referenceDecision;
        [SerializeField] private Vector3 sourceAxisCorrectionEuler;

        public string Provider => provider;
        public string SourceAssetPath => sourceAssetPath;
        public string ReferenceDecision => referenceDecision;
        public Vector3 SourceAxisCorrectionEuler => sourceAxisCorrectionEuler;

        public void Configure(
            string sourceProvider,
            string sourcePath,
            string decision,
            Vector3 axisCorrectionEuler)
        {
            if (string.IsNullOrWhiteSpace(sourceProvider)) throw new ArgumentException("Provider is required.", nameof(sourceProvider));
            if (string.IsNullOrWhiteSpace(sourcePath)) throw new ArgumentException("Source path is required.", nameof(sourcePath));
            if (string.IsNullOrWhiteSpace(decision)) throw new ArgumentException("Reference decision is required.", nameof(decision));
            provider = sourceProvider;
            sourceAssetPath = sourcePath;
            referenceDecision = decision;
            sourceAxisCorrectionEuler = axisCorrectionEuler;
        }
    }
}
