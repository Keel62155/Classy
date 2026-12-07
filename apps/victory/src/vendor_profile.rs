//! Graphics card maker profiles for the AIO build: which maker the run plays
//! on, and the `VICTORY_*` defaults chosen for that maker.
//!
//! The idea and the NVIDIA values are upstream's (`victory-shader`
//! `emit::vendor`, #12, e42fffa); here the profile lives in the app instead
//! of the shader translator, so the translator's hash (`victory-gpu`'s
//! `build.rs`, the shader cache key) is unchanged and the shader cache made
//! by the AIO build stays valid.
//!
//! A profile only fills in settings nobody set: an environment variable, a
//! launcher option or a menu file value always wins, so an A/B run stays an
//! A/B run. `VICTORY_VENDOR=nvidia|amd|intel` plays as that maker (to try a
//! profile elsewhere; `auto` or unset: the card's own),
//! `VICTORY_VENDOR_PROFILE=0` sets nothing.

/// A graphics card maker, from the adapter's PCI vendor id.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum Vendor {
    Nvidia,
    Amd,
    Intel,
    Other,
}

impl Vendor {
    pub(crate) fn from_pci(id: u32) -> Self {
        match id {
            0x10de => Self::Nvidia,
            0x1002 | 0x1022 => Self::Amd,
            0x8086 => Self::Intel,
            _ => Self::Other,
        }
    }

    /// `VICTORY_VENDOR`'s spelling (any case); `auto` and the rest: none.
    pub(crate) fn named(name: &str) -> Option<Self> {
        match name.trim().to_ascii_lowercase().as_str() {
            "nvidia" => Some(Self::Nvidia),
            "amd" => Some(Self::Amd),
            "intel" => Some(Self::Intel),
            _ => None,
        }
    }

    pub(crate) fn name(self) -> &'static str {
        match self {
            Self::Nvidia => "NVIDIA",
            Self::Amd => "AMD",
            Self::Intel => "Intel",
            Self::Other => "other",
        }
    }

    /// The defaults of this maker's profile: `(variable, value)`.
    pub(crate) fn profile(self) -> &'static [(&'static str, &'static str)] {
        match self {
            Self::Nvidia => NVIDIA,
            Self::Amd | Self::Intel | Self::Other => &[],
        }
    }
}

/// NVIDIA's defaults. Upstream's A/B (RTX 4060, Series S, A/B/A/B): 6.63 ->
/// 7.88 fps with both; on an RX 9060 XT the same was a loss (16 -> 6.8 fps),
/// so AMD and Intel keep them off. Not yet measured on this AIO build.
/// `VICTORY_LAZY_GUARD` is on by default inside the feature and is not set
/// here.
const NVIDIA: &[(&str, &str)] = &[("VICTORY_LAZY_COMPARE_MB", "64"), ("VICTORY_LAZY_NARROW", "1")];

/// The profile's settings that `is_set` says nobody set, in the profile's order.
pub(crate) fn unset(
    profile: &'static [(&'static str, &'static str)],
    is_set: impl Fn(&str) -> bool,
) -> Vec<(&'static str, &'static str)> {
    profile.iter().copied().filter(|(name, _)| !is_set(name)).collect()
}

/// A setting counts as set when it is present and not empty (the launch
/// script removes a key cleared in the environment editor; an empty value is
/// still nobody's choice).
fn is_set(name: &str) -> bool {
    std::env::var_os(name).is_some_and(|v| !v.is_empty())
}

/// The maker to play as: `VICTORY_VENDOR` if it names one, else the card's.
pub(crate) fn chosen(forced: Option<&str>, card: Option<Vendor>) -> (Vendor, bool) {
    match forced.and_then(Vendor::named) {
        Some(v) => (v, true),
        None => (card.unwrap_or(Vendor::Other), false),
    }
}

/// The card the run plays on (the same choice the device makes,
/// `VICTORY_ADAPTER` included), as `(vendor, name)`.
#[cfg(windows)]
fn card() -> Option<(Vendor, String)> {
    let (adapter, name, _) = victory_shader::emit::host::hardware_adapter()?;
    // SAFETY: a plain query of an adapter DXGI just gave.
    let desc = unsafe { adapter.GetDesc1() }.ok()?;
    Some((Vendor::from_pci(desc.VendorId), name))
}

#[cfg(not(windows))]
fn card() -> Option<(Vendor, String)> {
    None
}

/// Finds the maker and sets its profile's defaults that nobody set; returns
/// the start's line. Once, at the start.
///
/// # Safety
/// Sets environment variables: call before any other thread runs.
pub(crate) unsafe fn apply() -> String {
    let card = card();
    let forced_spec = std::env::var("VICTORY_VENDOR").ok();
    let (vendor, forced) = chosen(forced_spec.as_deref(), card.as_ref().map(|c| c.0));
    let on = std::env::var_os("VICTORY_VENDOR_PROFILE").is_none_or(|v| v != "0");
    let set = if on { unset(vendor.profile(), is_set) } else { Vec::new() };
    for (name, value) in &set {
        // SAFETY: the caller's promise: no other thread yet.
        unsafe { std::env::set_var(name, value) };
    }
    if let Some(spec) = forced_spec.as_deref().filter(|s| !forced && !s.trim().is_empty() && !s.trim().eq_ignore_ascii_case("auto")) {
        eprintln!("VIctory: VICTORY_VENDOR={spec}: expected nvidia, amd, intel or auto; the card's own maker is used");
    }
    describe(vendor, card.as_ref().map(|c| c.1.as_str()), forced, on, &set)
}

/// The start's line: `gpu vendor     NVIDIA (GeForce RTX 4060), profile: 2 default(s) set (A=1, B=2)`.
pub(crate) fn describe(vendor: Vendor, card: Option<&str>, forced: bool, on: bool, set: &[(&str, &str)]) -> String {
    let card = card.map(|c| format!(" ({c})")).unwrap_or_default();
    let how = if forced { ", forced by VICTORY_VENDOR" } else { "" };
    let profile = if !on {
        "profile off (VICTORY_VENDOR_PROFILE=0)".to_owned()
    } else if set.is_empty() {
        "profile: no defaults set".to_owned()
    } else {
        let list: Vec<String> = set.iter().map(|(n, v)| format!("{n}={v}")).collect();
        format!("profile: {} default(s) set ({})", set.len(), list.join(", "))
    };
    format!("{}{card}{how}, {profile}", vendor.name())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn pci_ids_and_names() {
        assert_eq!(Vendor::from_pci(0x10de), Vendor::Nvidia);
        assert_eq!(Vendor::from_pci(0x1002), Vendor::Amd);
        assert_eq!(Vendor::from_pci(0x1022), Vendor::Amd);
        assert_eq!(Vendor::from_pci(0x8086), Vendor::Intel);
        assert_eq!(Vendor::from_pci(0x1414), Vendor::Other);
        assert_eq!(Vendor::named(" NVIDIA "), Some(Vendor::Nvidia));
        assert_eq!(Vendor::named("amd"), Some(Vendor::Amd));
        assert_eq!(Vendor::named("auto"), None);
        assert_eq!(Vendor::named(""), None);
    }

    #[test]
    fn lazy_compare_is_only_an_nvidia_default() {
        let lazy = |v: Vendor| v.profile().iter().any(|(n, _)| n.starts_with("VICTORY_LAZY"));
        assert!(lazy(Vendor::Nvidia));
        assert!(!lazy(Vendor::Amd));
        assert!(!lazy(Vendor::Intel));
        assert!(!lazy(Vendor::Other));
    }

    #[test]
    fn a_profile_never_overrides_what_was_set() {
        let set = unset(NVIDIA, |name| name == "VICTORY_LAZY_COMPARE_MB");
        assert_eq!(set, vec![("VICTORY_LAZY_NARROW", "1")]);
        assert!(unset(NVIDIA, |_| true).is_empty());
        assert_eq!(unset(NVIDIA, |_| false).len(), 2);
    }

    #[test]
    fn forced_vendor_wins_over_the_card_and_auto_does_not() {
        assert_eq!(chosen(Some("amd"), Some(Vendor::Nvidia)), (Vendor::Amd, true));
        assert_eq!(chosen(Some("auto"), Some(Vendor::Nvidia)), (Vendor::Nvidia, false));
        assert_eq!(chosen(Some("bogus"), Some(Vendor::Amd)), (Vendor::Amd, false));
        assert_eq!(chosen(None, None), (Vendor::Other, false));
        // An AMD card forced to play as NVIDIA gets NVIDIA's profile (to try it), and the reverse none.
        assert!(!chosen(Some("nvidia"), Some(Vendor::Amd)).0.profile().is_empty());
        assert!(chosen(Some("amd"), Some(Vendor::Nvidia)).0.profile().is_empty());
    }

    #[test]
    fn describe_says_what_was_set() {
        let line = describe(Vendor::Nvidia, Some("RTX"), false, true, &[("VICTORY_LAZY_NARROW", "1")]);
        assert_eq!(line, "NVIDIA (RTX), profile: 1 default(s) set (VICTORY_LAZY_NARROW=1)");
        assert!(describe(Vendor::Amd, None, true, false, &[]).contains("forced by VICTORY_VENDOR, profile off"));
    }
}
