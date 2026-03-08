using System.Text.Json.Serialization;

namespace Ingestor.Plugin.CrowdStrikeLocal.Models;

   public class CrowdStrikeDetailDto
    {
        [JsonPropertyName("errors")] public CrowdStrikeError[]? Errors { get; set; }
        [JsonPropertyName("meta")] public CrowdStrikeDetailDtoMeta? Meta { get; set; }
        [JsonPropertyName("resources")] public List<CrowdStrikeDetailDtoResource> Resources { get; set; } = [];
    }

    public class CrowdStrikeError
    {
        [JsonPropertyName("code")] public long Code { get; set; }
        [JsonPropertyName("id")] public string? Id { get; set; }
        [JsonPropertyName("message")] public string? Message { get; set; }
    }

    public class CrowdStrikeDetailDtoMeta
    {
        [JsonPropertyName("pagination")] public CrowdStrikePagination? Pagination { get; set; }
        [JsonPropertyName("powered_by")] public string? PoweredBy { get; set; }
        [JsonPropertyName("query_time")] public double QueryTime { get; set; }
        [JsonPropertyName("trace_id")] public string? TraceId { get; set; }
        [JsonPropertyName("writes")] public CrowdStrikeWrites? Writes { get; set; }
    }

    public class CrowdStrikePagination
    {
        [JsonPropertyName("limit")] public long Limit { get; set; }
        [JsonPropertyName("offset")] public long Offset { get; set; }
        [JsonPropertyName("total")] public long Total { get; set; }
    }

    public class CrowdStrikeWrites
    {
        [JsonPropertyName("resources_affected")]
        public long ResourcesAffected { get; set; }
    }

    public class CrowdStrikeDetailDtoResource
    {
        [JsonPropertyName("agent_load_flags")] public string? AgentLoadFlags { get; set; }
        [JsonPropertyName("agent_local_time")] public string? AgentLocalTime { get; set; }
        [JsonPropertyName("agent_version")] public string? AgentVersion { get; set; }

        [JsonPropertyName("base_image_version")]
        public string? BaseImageVersion { get; set; }

        [JsonPropertyName("bios_manufacturer")]
        public string? BiosManufacturer { get; set; }

        [JsonPropertyName("bios_version")] public string? BiosVersion { get; set; }
        [JsonPropertyName("build_number")] public string? BuildNumber { get; set; }
        [JsonPropertyName("chassis_type")] public string? ChassisType { get; set; }

        [JsonPropertyName("chassis_type_desc")]
        public string? ChassisTypeDesc { get; set; }

        [JsonPropertyName("cid")] public string? Cid { get; set; }
        [JsonPropertyName("config_id_base")] public string? ConfigIdBase { get; set; }
        [JsonPropertyName("config_id_build")] public string? ConfigIdBuild { get; set; }

        [JsonPropertyName("config_id_platform")]
        public string? ConfigIdPlatform { get; set; }

        [JsonPropertyName("connection_ip")] public string? ConnectionIp { get; set; }

        [JsonPropertyName("connection_mac_address")]
        public string? ConnectionMacAddress { get; set; }

        [JsonPropertyName("cpu_signature")] public string? CpuSignature { get; set; }
        [JsonPropertyName("cpu_vendor")] public string? CpuVendor { get; set; }

        [JsonPropertyName("default_gateway_ip")]
        public string? DefaultGatewayIp { get; set; }

        [JsonPropertyName("deployment_type")] public string? DeploymentType { get; set; }

        [JsonPropertyName("detection_suppression_status")]
        public string? DetectionSuppressionStatus { get; set; }

        [JsonPropertyName("device_id")] public string? DeviceId { get; set; }
        [JsonPropertyName("device_policies")] public CrowdStrikeDevicePolicies? DevicePolicies { get; set; }
        [JsonPropertyName("email")] public string? Email { get; set; }
        [JsonPropertyName("external_ip")] public string? ExternalIp { get; set; }

        [JsonPropertyName("first_login_timestamp")]
        public string? FirstLoginTimestamp { get; set; }

        [JsonPropertyName("first_seen")] public string? FirstSeen { get; set; }
        [JsonPropertyName("group_hash")] public string? GroupHash { get; set; }
        [JsonPropertyName("groups")] public string[]? Groups { get; set; }

        [JsonPropertyName("host_hidden_status")]
        public string? HostHiddenStatus { get; set; }

        [JsonPropertyName("host_utc_offset")] public string? HostUtcOffset { get; set; }
        [JsonPropertyName("hostname")] public string? Hostname { get; set; }
        [JsonPropertyName("instance_id")] public string? InstanceId { get; set; }

        [JsonPropertyName("internet_exposure")]
        public string? InternetExposure { get; set; }

        [JsonPropertyName("k8s_cluster_git_version")]
        public string? K8SClusterGitVersion { get; set; }

        [JsonPropertyName("k8s_cluster_id")] public string? K8SClusterId { get; set; }

        [JsonPropertyName("k8s_cluster_version")]
        public string? K8SClusterVersion { get; set; }

        [JsonPropertyName("kernel_version")] public string? KernelVersion { get; set; }

        [JsonPropertyName("last_login_timestamp")]
        public string? LastLoginTimestamp { get; set; }

        [JsonPropertyName("last_login_uid")] public string? LastLoginUid { get; set; }
        [JsonPropertyName("last_login_user")] public string? LastLoginUser { get; set; }

        [JsonPropertyName("last_login_user_sid")]
        public string? LastLoginUserSid { get; set; }

        [JsonPropertyName("last_reboot")] public string? LastReboot { get; set; }
        [JsonPropertyName("last_seen")] public string? LastSeen { get; set; }

        [JsonPropertyName("linux_sensor_mode")]
        public string? LinuxSensorMode { get; set; }

        [JsonPropertyName("local_ip")] public string? LocalIp { get; set; }
        [JsonPropertyName("mac_address")] public string? MacAddress { get; set; }
        [JsonPropertyName("machine_domain")] public string? MachineDomain { get; set; }
        [JsonPropertyName("major_version")] public string? MajorVersion { get; set; }
        [JsonPropertyName("managed_apps")] public CrowdStrikeManagedApps? ManagedApps { get; set; }
        [JsonPropertyName("meta")] public CrowdStrikeResourceMeta? Meta { get; set; }

        [JsonPropertyName("migration_completed_time")]
        public string? MigrationCompletedTime { get; set; }

        [JsonPropertyName("minor_version")] public string? MinorVersion { get; set; }

        [JsonPropertyName("modified_timestamp")]
        public string? ModifiedTimestamp { get; set; }

        [JsonPropertyName("notes")] public string[]? Notes { get; set; }
        [JsonPropertyName("os_build")] public string? OsBuild { get; set; }
        [JsonPropertyName("os_product_name")] public string? OsProductName { get; set; }
        [JsonPropertyName("os_version")] public string? OsVersion { get; set; }
        [JsonPropertyName("ou")] public string[]? Ou { get; set; }
        [JsonPropertyName("platform_id")] public string? PlatformId { get; set; }
        [JsonPropertyName("platform_name")] public string? PlatformName { get; set; }
        [JsonPropertyName("pod_annotations")] public string[]? PodAnnotations { get; set; }
        [JsonPropertyName("pod_host_ip4")] public string? PodHostIp4 { get; set; }
        [JsonPropertyName("pod_host_ip6")] public string? PodHostIp6 { get; set; }
        [JsonPropertyName("pod_hostname")] public string? PodHostname { get; set; }
        [JsonPropertyName("pod_id")] public string? PodId { get; set; }
        [JsonPropertyName("pod_ip4")] public string? PodIp4 { get; set; }
        [JsonPropertyName("pod_ip6")] public string? PodIp6 { get; set; }
        [JsonPropertyName("pod_labels")] public string[]? PodLabels { get; set; }
        [JsonPropertyName("pod_name")] public string? PodName { get; set; }
        [JsonPropertyName("pod_namespace")] public string? PodNamespace { get; set; }

        [JsonPropertyName("pod_service_account_name")]
        public string? PodServiceAccountName { get; set; }

        [JsonPropertyName("pointer_size")] public string? PointerSize { get; set; }
        [JsonPropertyName("policies")] public CrowdStrikePolicyState[]? Policies { get; set; }
        [JsonPropertyName("product_type")] public string? ProductType { get; set; }

        [JsonPropertyName("product_type_desc")]
        public string? ProductTypeDesc { get; set; }

        [JsonPropertyName("provision_status")] public string? ProvisionStatus { get; set; }

        [JsonPropertyName("reduced_functionality_mode")]
        public string? ReducedFunctionalityMode { get; set; }

        [JsonPropertyName("release_group")] public string? ReleaseGroup { get; set; }
        [JsonPropertyName("rtr_state")] public string? RtrState { get; set; }
        [JsonPropertyName("serial_number")] public string? SerialNumber { get; set; }

        [JsonPropertyName("service_pack_major")]
        public string? ServicePackMajor { get; set; }

        [JsonPropertyName("service_pack_minor")]
        public string? ServicePackMinor { get; set; }

        [JsonPropertyName("service_provider")] public string? ServiceProvider { get; set; }

        [JsonPropertyName("service_provider_account_id")]
        public string? ServiceProviderAccountId { get; set; }

        [JsonPropertyName("site_name")] public string? SiteName { get; set; }
        [JsonPropertyName("status")] public string? Status { get; set; }

        [JsonPropertyName("system_manufacturer")]
        public string? SystemManufacturer { get; set; }

        [JsonPropertyName("system_product_name")]
        public string? SystemProductName { get; set; }

        [JsonPropertyName("tags")] public string[]? Tags { get; set; }
        [JsonPropertyName("zone_group")] public string? ZoneGroup { get; set; }
    }

    public class CrowdStrikeDevicePolicies
    {
        [JsonPropertyName("airlock")] public CrowdStrikePolicyState? Airlock { get; set; }
        [JsonPropertyName("automox")] public CrowdStrikePolicyState? Automox { get; set; }

        [JsonPropertyName("aws-verified-access")]
        public CrowdStrikePolicyState? AwsVerifiedAccess { get; set; }

        [JsonPropertyName("data-protection")] public CrowdStrikePolicyState? DataProtection { get; set; }
        [JsonPropertyName("device_control")] public CrowdStrikePolicyState? DeviceControl { get; set; }
        [JsonPropertyName("fim")] public CrowdStrikePolicyState? Fim { get; set; }
        [JsonPropertyName("firewall")] public CrowdStrikePolicyState? Firewall { get; set; }
        [JsonPropertyName("global_config")] public CrowdStrikePolicyState? GlobalConfig { get; set; }
        [JsonPropertyName("host-retention")] public CrowdStrikePolicyState? HostRetention { get; set; }

        [JsonPropertyName("identity-protection")]
        public CrowdStrikePolicyState? IdentityProtection { get; set; }

        [JsonPropertyName("jumpcloud")] public CrowdStrikePolicyState? Jumpcloud { get; set; }

        [JsonPropertyName("kubernetes-admission-control")]
        public CrowdStrikePolicyState? KubernetesAdmissionControl { get; set; }

        [JsonPropertyName("mobile")] public CrowdStrikePolicyState? Mobile { get; set; }
        [JsonPropertyName("netskope")] public CrowdStrikePolicyState? Netskope { get; set; }
        [JsonPropertyName("prevention")] public CrowdStrikePolicyState? Prevention { get; set; }
        [JsonPropertyName("remote_response")] public CrowdStrikePolicyState? RemoteResponse { get; set; }
        [JsonPropertyName("sca")] public CrowdStrikePolicyState? Sca { get; set; }
        [JsonPropertyName("sensor_update")] public CrowdStrikePolicyState? SensorUpdate { get; set; }
        [JsonPropertyName("system-tray")] public CrowdStrikePolicyState? SystemTray { get; set; }
        [JsonPropertyName("ztl")] public CrowdStrikePolicyState? Ztl { get; set; }
    }

    public class CrowdStrikePolicyState
    {
        [JsonPropertyName("applied")] public bool Applied { get; set; }
        [JsonPropertyName("applied_date")] public DateTime? AppliedDate { get; set; }
        [JsonPropertyName("assigned_date")] public DateTime? AssignedDate { get; set; }
        [JsonPropertyName("exempt")] public bool Exempt { get; set; }
        [JsonPropertyName("policy_id")] public string? PolicyId { get; set; }
        [JsonPropertyName("policy_type")] public string? PolicyType { get; set; }
        [JsonPropertyName("rule_groups")] public string[]? RuleGroups { get; set; }
        [JsonPropertyName("rule_set_id")] public string? RuleSetId { get; set; }
        [JsonPropertyName("settings_hash")] public string? SettingsHash { get; set; }

        [JsonPropertyName("uninstall_protection")]
        public string? UninstallProtection { get; set; }
    }

    public class CrowdStrikeManagedApps
    {
        [JsonPropertyName("airlock")] public CrowdStrikeManagedAppVersion? Airlock { get; set; }
        [JsonPropertyName("automox")] public CrowdStrikeManagedAppVersion? Automox { get; set; }

        [JsonPropertyName("aws-verified-access")]
        public CrowdStrikeManagedAppVersion? AwsVerifiedAccess { get; set; }

        [JsonPropertyName("identity-protection")]
        public CrowdStrikeManagedAppVersion? IdentityProtection { get; set; }

        [JsonPropertyName("jumpcloud")] public CrowdStrikeManagedAppVersion? Jumpcloud { get; set; }
        [JsonPropertyName("netskope")] public CrowdStrikeManagedAppVersion? Netskope { get; set; }
    }

    public class CrowdStrikeManagedAppVersion
    {
        [JsonPropertyName("version")] public string? Version { get; set; }
    }

    public class CrowdStrikeResourceMeta
    {
        [JsonPropertyName("version")] public string? Version { get; set; }
        [JsonPropertyName("version_string")] public string? VersionString { get; set; }
    }
