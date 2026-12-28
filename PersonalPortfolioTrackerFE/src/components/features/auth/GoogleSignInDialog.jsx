import { useEffect, useRef, useState } from "react";
import { GoogleLogin } from "@react-oauth/google";
import { useNavigate } from "react-router-dom";
import axiosInstance from "../../../utils/axiosInstance";
import { saveAuthSession } from "../../../utils/authSession";

const copy = {
  en: {
    title: "Sign in to WMP", google: "Continue with Google. If you’ve enabled two-step verification, have your authenticator ready.",
    code: "6-digit authenticator code",
    verify: "Verify and sign in", wait: "Verifying…", retry: "Start again", close: "Close",
    error: "Sign-in could not be verified. Please try again.", help: "Get help",
  },
  vi: {
    title: "Đăng nhập WMP", google: "Tiếp tục với Google. Nếu đã bật xác thực hai bước, hãy mở ứng dụng Authenticator.",
    code: "Mã xác thực 6 chữ số",
    verify: "Xác thực và đăng nhập", wait: "Đang xác thực…", retry: "Bắt đầu lại", close: "Đóng",
    error: "Không thể xác thực đăng nhập. Vui lòng thử lại.", help: "Cần hỗ trợ?",
  },
};

export default function GoogleSignInDialog({ language, onClose }) {
  const dialog = useRef(null);
  const requests = useRef(null);
  const navigate = useNavigate();
  const text = copy[language];
  const [challenge, setChallenge] = useState(null);
  const [code, setCode] = useState("");
  const [error, setError] = useState("");
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const element = dialog.current;
    const controller = new AbortController();
    requests.current = controller;
    element.showModal();
    return () => {
      controller.abort();
      element.close();
    };
  }, []);

  async function startGoogleSignIn({ credential }) {
    if (!credential || busy) return;
    setBusy(true);
    setError("");
    const { signal } = requests.current;
    try {
      const { data } = await axiosInstance.post("/Auth/google-login", { idToken: credential }, { signal });
      if (signal.aborted) return;
      if (data.session?.token) {
        saveAuthSession(data.session);
        navigate("/investor", { replace: true });
      } else if (data.mfa?.challenge) {
        setChallenge(data.mfa);
      } else {
        setError(text.error);
      }
    } catch (err) {
      if (!signal.aborted) setError(err.response?.data?.message || text.error);
    } finally {
      if (!signal.aborted) setBusy(false);
    }
  }

  async function verify(event) {
    event.preventDefault();
    if (busy || !challenge || !/^[0-9]{6}$/.test(code)) return;
    setBusy(true);
    setError("");
    const { signal } = requests.current;
    try {
      const { data } = await axiosInstance.post("/Auth/verify-mfa", { challenge: challenge.challenge, code }, { signal });
      if (signal.aborted) return;
      saveAuthSession(data);
      navigate("/investor", { replace: true });
    } catch (err) {
      if (!signal.aborted) {
        setCode("");
        setError(err.response?.data?.message || text.error);
        if (err.response?.status === 409) setChallenge(null);
      }
    } finally {
      if (!signal.aborted) setBusy(false);
    }
  }

  return (
    <dialog ref={dialog} onCancel={onClose} aria-labelledby="sign-in-title" className="m-auto max-h-[90dvh] w-[calc(100%-2rem)] max-w-md overflow-y-auto rounded-2xl border border-slate-700 bg-slate-900 p-5 text-slate-100 shadow-2xl backdrop:bg-slate-950/80 sm:p-7">
      <div className="flex items-start justify-between gap-4">
        <h2 id="sign-in-title" className="text-xl font-bold">{text.title}</h2>
        <button type="button" onClick={onClose} className="rounded-full px-3 py-1 text-sm text-slate-300 hover:bg-slate-700">{text.close}</button>
      </div>

      {!challenge ? (
        <div className="mt-4 space-y-4 text-center">
          <p className="text-sm text-slate-300">{text.google}</p>
          <div className="flex justify-center">
            {busy ? <p role="status">{text.wait}</p> : <GoogleLogin onSuccess={startGoogleSignIn} onError={() => setError(text.error)} locale={language} shape="pill" />}
          </div>
        </div>
      ) : (
        <form onSubmit={verify} className="mt-4 space-y-4">
          <label className="block space-y-2 text-sm font-semibold">
            <span>{text.code}</span>
            <input type="text" inputMode="numeric" autoComplete="one-time-code" maxLength={6} value={code} onChange={(event) => setCode(event.target.value.replace(/[^0-9]/g, ""))} required className="w-full rounded-lg border border-slate-600 bg-slate-950 px-4 py-3 text-base tracking-widest" />
          </label>
          <button type="submit" disabled={busy || code.length !== 6} className="w-full rounded-full bg-pink-500 px-4 py-2.5 font-semibold text-white hover:bg-pink-600 disabled:opacity-50">{busy ? text.wait : text.verify}</button>
          <button type="button" disabled={busy} onClick={() => { setChallenge(null); setCode(""); setError(""); }} className="text-sm text-pink-300 hover:underline">{text.retry}</button>
        </form>
      )}
      {error && <p role="alert" className="mt-4 text-sm text-rose-300">{error}</p>}
      <a href="/#contact" className="mt-5 inline-block text-sm text-pink-300 hover:underline">{text.help}</a>
    </dialog>
  );
}
