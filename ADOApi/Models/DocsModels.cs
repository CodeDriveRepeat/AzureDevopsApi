using System.ComponentModel.DataAnnotations;
using System.Collections.Generic;

namespace ADOApi.Models
{
    public class DocsPreviewRequest
    {
        [Required]
        public string Project { get; set; } = string.Empty;
        [Required]
        public string RepositoryId { get; set; } = string.Empty;
        [Required, MinLength(1)]
        public List<string> FilesToGenerate { get; set; } = new List<string>();
    }

    public class DocsPreviewResponse
    {
        public List<GeneratedFile> GeneratedFiles { get; set; } = new List<GeneratedFile>();
    }

    public class GeneratedFile
    {
        [Required]
        public string FileName { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
    }

    public class DocsApplyRequest
    {
        [Required]
        public string Project { get; set; } = string.Empty;
        [Required]
        public string RepositoryId { get; set; } = string.Empty;
        [Required, MinLength(1)]
        public List<GeneratedFile> FilesToApply { get; set; } = new List<GeneratedFile>();
        [Required]
        public string Branch { get; set; } = "master";
        public string CommitMessage { get; set; } = "Update documentation";
    }

    public class DocsApplyResponse
    {
        public List<string> FilesWritten { get; set; } = new List<string>();
        [Required]
        public string Branch { get; set; } = string.Empty;
        public string CommitId { get; set; } = string.Empty;
    }
}