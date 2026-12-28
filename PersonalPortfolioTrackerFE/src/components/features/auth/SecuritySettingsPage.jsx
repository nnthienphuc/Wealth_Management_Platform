import { useEffect, useState } from "react";
import { GoogleLogin } from "@react-oauth/google";
import { QRCodeSVG } from "qrcode.react";
import axiosInstance from "../../../utils/axiosInstance";
import { saveAuthSession } from "../../../utils/authSession";

export default function SecuritySettingsPage() {
  const linkedEmail = localStorage.getItem("email");
  const [enabled, setEnabled] = useState(null);
  const [step, setStep] = useState(null);
  const [setup, setSetup] = useState(null);
  const [code, setCode] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [notice, setNotice] = useState("");

  useEffect(() => {
    const controller = new AbortController();
    axiosInstance.get("/Auth/mfa", { signal: controller.signal })
      .then(({ data }) => setEnabled(data.enabled))
      .catch(() => {
        if (!controller.signal.aborted) setError("Could not load your security settings. Refresh to try again.");
      });
    return () => controller.abort();
  }, []);

  function changeStep(nextStep) {
    setStep(nextStep);
    setSetup(null);
    setCode("");
    setError("");
    setNotice("");
  }

  async function startSetup({ credential }) {
    if (!credential || busy) return;
    setBusy(true);
    setError("");
    try {
      const { data } = await axiosInstance.post("/Auth/mfa/setup", { idToken: credential });
      setSetup(data);
      setStep("setup");
    } catch (err) {
      setError(err.response?.status >= 500
        ? "Two-step verification is temporarily unavailable. Please try again later."
        : err.response?.data?.message || "Could not set up MFA. Try again.");
    } finally {
      setBusy(false);
    }
  }

  async function confirm(event) {
    event.preventDefault();
    if (busy || !/^[0-9]{6}$/.test(code)) return;
    const turnOn = step === "setup";
    setBusy(true);
    setError("");
    try {
      const { data } = turnOn
        ? await axiosInstance.post("/Auth/mfa/enable", { challenge: setup.challenge, code })
        : await axiosInstance.post("/Auth/mfa/disable", { code });
      saveAuthSession(data);
      setEnabled(turnOn);
      changeStep(null);
      setNotice(turnOn ? "Two-step verification enabled." : "Two-step verification disabled.");
    } catch (err) {
      if (turnOn && err.response?.status === 409) changeStep("google");
      setError(err.response?.data?.message || "Could not verify the code. Try again.");
      setCode("");
    } finally {
      setBusy(false);
    }
  }

  const setupUri = setup?.setupKey &&
    `otpauth://totp/WMP:${encodeURIComponent(setup.email)}?secret=${setup.setupKey}&issuer=WMP&digits=6&period=30`;
  const primary = "rounded-full bg-pink-700 px-5 py-2.5 font-semibold text-white transition-colors hover:bg-pink-800 disabled:opacity-50";

  return (
    <section className="mx-auto w-full max-w-2xl p-4 sm:p-6">
      <h1 className="mb-5 text-2xl font-bold text-slate-900">Security</h1>
      <div className="space-y-4 rounded-2xl border border-slate-200 bg-white p-5 shadow-sm sm:p-6">
        <div className="flex flex-wrap items-center justify-between gap-2">
          <h2 className="text-lg font-bold text-slate-900">Two-step verification</h2>
          {enabled !== null && <span className="rounded-full bg-slate-100 px-3 py-1 text-sm font-semibold text-slate-700">{enabled ? "On" : "Off"}</span>}
        </div>
        <p className="text-sm leading-relaxed text-slate-600">When enabled, sign in with Google and enter a code from Microsoft Authenticator or another compatible app.</p>

        {enabled === null && !error && <p role="status" className="text-sm text-slate-600">Loading…</p>}
        {enabled !== null && !step && (
          <button type="button" className={primary} onClick={() => changeStep(enabled ? "disable" : "google")}>
            {enabled ? "Turn off MFA" : "Set up MFA"}
          </button>
        )}

        {step === "google" && (
          <div className="space-y-3">
            <p className="text-sm text-slate-700">Confirm your linked Google account before adding an authenticator.</p>
            {busy ? <p role="status">Verifying…</p> : (
              <GoogleLogin
                onSuccess={startSetup}
                onError={() => setError("Google confirmation failed. Try again.")}
                login_hint={linkedEmail || undefined}
                text="continue_with"
                shape="pill"
              />
            )}
          </div>
        )}

        {(step === "setup" || step === "disable") && (
          <form onSubmit={confirm} className="space-y-4">
            {step === "setup" && setupUri && (
              <div className="space-y-3 text-sm text-slate-700">
                <p>In your authenticator app, add an account and scan this QR code.</p>
                <QRCodeSVG value={setupUri} size={170} marginSize={4} title="Authenticator setup QR code" />
                <details>
                  <summary className="cursor-pointer">Enter a setup key manually</summary>
                  <code className="break-all">{setup.setupKey}</code>
                </details>
              </div>
            )}
            {step === "disable" && <p className="text-sm text-slate-700">Enter a fresh code from your authenticator to turn MFA off.</p>}
            <label className="block max-w-xs space-y-2 text-sm font-semibold text-slate-700">
              <span>6-digit authenticator code</span>
              <input type="text" inputMode="numeric" autoComplete="one-time-code" maxLength={6} value={code} onChange={(event) => setCode(event.target.value.replace(/[^0-9]/g, ""))} required className="w-full rounded-lg border border-slate-300 px-4 py-2.5 text-base tracking-widest" />
            </label>
            <button type="submit" disabled={busy || code.length !== 6} className={primary}>{busy ? "Verifying…" : step === "setup" ? "Enable MFA" : "Confirm turn off"}</button>
          </form>
        )}

        {step && <button type="button" disabled={busy} onClick={() => changeStep(null)} className="text-sm font-semibold text-slate-600 hover:underline disabled:opacity-50">Cancel</button>}
        {error && <p role="alert" className="text-sm font-medium text-rose-700">{error}</p>}
        {notice && <p role="status" className="text-sm font-medium text-emerald-700">{notice}</p>}
      </div>
    </section>
  );
}
