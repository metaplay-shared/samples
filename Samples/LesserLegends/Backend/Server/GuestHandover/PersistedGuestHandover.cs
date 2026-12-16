using Metaplay.Cloud.Persistence;
using Microsoft.EntityFrameworkCore;
using System;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Game.Server.GuestHandover
{
    /// <summary>
    /// A guest credential parked under a single-use handover code until an installed web app exchanges it, or until it
    /// expires and the sweeper deletes it (docs/design/installed-web-app.md). <see cref="ExpiresAt"/> bounds how long the plaintext
    /// auth token rests here.
    /// </summary>
    [Table("GuestHandovers")]
    [Index(nameof(ExpiresAt))]
    [Index(nameof(PlayerId))]
    public class PersistedGuestHandover : IPersistedItem
    {
        /// <summary>The handover code: 128 random bits as 32 uppercase hexadecimal digits.</summary>
        [Key]
        [PartitionKey]
        [Required]
        [Column(TypeName = "char(32)")]
        public string Code { get; set; }

        [Required]
        [MaxLength(64)]
        [Column(TypeName = "varchar(64)")]
        public string DeviceId { get; set; }

        [Required]
        [MaxLength(64)]
        [Column(TypeName = "varchar(64)")]
        public string AuthToken { get; set; }

        /// <summary>The player the credential authenticates as, as an entity id string.</summary>
        [Required]
        [MaxLength(64)]
        [Column(TypeName = "varchar(64)")]
        public string PlayerId { get; set; }

        [Required]
        [Column(TypeName = "DateTime")]
        public DateTime CreatedAt { get; set; }

        [Required]
        [Column(TypeName = "DateTime")]
        public DateTime ExpiresAt { get; set; }
    }
}
