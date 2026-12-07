//! One tracing setup for every binary.
//!
//! Filter with `VICTORY_LOG` (falls back to `RUST_LOG`), e.g.
//! `VICTORY_LOG=victory_loader=trace,info`. Debug and trace output exist
//! only in builds with the `diagnostics` feature; a plain release build
//! logs info and above whatever the filter asks for.
//!
//! `VICTORY_LOG_FILE=<path>`: every line is added to that file too, without
//! colours (`victory play` names one for each start).
//!
//! Lines go to stderr through a thread of their own, queued, and dropped
//! (counted, and said so) when the queue is full: a reader of stderr that
//! stops reading (Windows PowerShell holds a program's stderr back in some
//! pipelines and redirections) never stops a thread that logs. The file
//! gets every line.

use tracing_subscriber::EnvFilter;
use tracing_subscriber::filter::LevelFilter;
use tracing_subscriber::layer::SubscriberExt;
use tracing_subscriber::util::SubscriberInitExt;

/// The most verbose level this build can log.
const CAP: LevelFilter = if cfg!(feature = "diagnostics") {
    LevelFilter::TRACE
} else {
    LevelFilter::INFO
};

pub fn init(default_level: &str) {
    let filter = std::env::var("VICTORY_LOG")
        .or_else(|_| std::env::var("RUST_LOG"))
        .ok()
        .and_then(|v| EnvFilter::try_new(v).ok())
        .unwrap_or_else(|| EnvFilter::new(default_level));
    // (Opened again right after it was made: a virus scanner may hold a new
    // file for a moment, so a refusal is tried again a few times.)
    let open = |path: &std::ffi::OsString| {
        let mut tries = 0;
        loop {
            match std::fs::OpenOptions::new().create(true).append(true).open(path) {
                Ok(file) => return Some(file),
                Err(_) if tries < 20 => {
                    tries += 1;
                    std::thread::sleep(std::time::Duration::from_millis(50));
                }
                Err(e) => {
                    eprintln!("VICTORY_LOG_FILE: no log file ({e}); this run logs to this window only");
                    return None;
                }
            }
        }
    };
    let file = std::env::var_os("VICTORY_LOG_FILE")
        .filter(|path| !path.is_empty())
        .and_then(|path| open(&path))
        .map(|file| {
            tracing_subscriber::fmt::layer()
                .with_target(true)
                .with_ansi(false)
                .with_writer(std::sync::Mutex::new(file))
        });
    let _ = tracing_subscriber::registry()
        .with(CAP)
        .with(filter)
        .with(
            tracing_subscriber::fmt::layer()
                .with_target(true)
                .with_writer(Lossy),
        )
        .with(file)
        .try_init();
}

/// Lines queued for stderr's thread; dropped past this.
const QUEUED: usize = 4096;

static QUEUE: std::sync::OnceLock<std::sync::mpsc::SyncSender<Vec<u8>>> = std::sync::OnceLock::new();
static DROPPED: std::sync::atomic::AtomicU64 = std::sync::atomic::AtomicU64::new(0);

/// stderr through [`QUEUE`]: a line per event.
struct Lossy;

/// One event's line, sent when the formatter is done with it.
struct LossyLine(Vec<u8>);

impl<'a> tracing_subscriber::fmt::MakeWriter<'a> for Lossy {
    type Writer = LossyLine;

    fn make_writer(&'a self) -> LossyLine {
        LossyLine(Vec::with_capacity(256))
    }
}

impl std::io::Write for LossyLine {
    fn write(&mut self, buf: &[u8]) -> std::io::Result<usize> {
        self.0.extend_from_slice(buf);
        Ok(buf.len())
    }

    fn flush(&mut self) -> std::io::Result<()> {
        Ok(())
    }
}

impl Drop for LossyLine {
    fn drop(&mut self) {
        if self.0.is_empty() {
            return;
        }
        let queue = QUEUE.get_or_init(|| {
            let (tx, rx) = std::sync::mpsc::sync_channel::<Vec<u8>>(QUEUED);
            let started = std::thread::Builder::new().name("victory-stderr".into()).spawn(move || {
                use std::io::Write as _;
                let mut told = 0;
                for line in rx {
                    let mut err = std::io::stderr().lock();
                    let dropped = DROPPED.load(std::sync::atomic::Ordering::Relaxed);
                    if dropped != told {
                        let _ = writeln!(err, "({} log lines not shown here: this window stopped reading; the log file has them)", dropped - told);
                        told = dropped;
                    }
                    let _ = err.write_all(&line);
                }
            });
            if started.is_err() {
                // No thread: lines go straight to stderr below.
                let (tx, _) = std::sync::mpsc::sync_channel(0);
                return tx;
            }
            tx
        });
        let line = std::mem::take(&mut self.0);
        match queue.try_send(line) {
            Ok(()) => {}
            Err(std::sync::mpsc::TrySendError::Full(_)) => {
                DROPPED.fetch_add(1, std::sync::atomic::Ordering::Relaxed);
            }
            Err(std::sync::mpsc::TrySendError::Disconnected(line)) => {
                use std::io::Write as _;
                let _ = std::io::stderr().write_all(&line);
            }
        }
    }
}

#[cfg(test)]
mod tests {
    #[test]
    fn a_line_is_sent_whole_when_its_writer_is_done() {
        use std::io::Write as _;
        use tracing_subscriber::fmt::MakeWriter as _;
        let mut w = super::Lossy.make_writer();
        let _ = write!(w, "a ");
        let _ = writeln!(w, "line");
        assert_eq!(w.0, b"a line
");
        drop(w);
        // An empty one sends nothing.
        drop(super::Lossy.make_writer());
    }
}
