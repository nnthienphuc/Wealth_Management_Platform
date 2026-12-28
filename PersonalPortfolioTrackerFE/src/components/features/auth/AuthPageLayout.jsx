import { ArrowLeft, CircleHelp } from "lucide-react";
import { Link } from "react-router-dom";

export default function AuthPageLayout({ children }) {
  return (
    <main className="flex min-h-screen flex-col bg-pink-50">
      <nav aria-label="Account navigation" className="mx-auto flex w-full max-w-5xl flex-wrap items-center justify-between gap-2 px-4 py-4 sm:px-6">
        <Link
          to="/"
          className="inline-flex min-h-11 items-center gap-2 rounded-full px-3 text-sm font-semibold text-slate-700 transition-colors hover:bg-white hover:text-pink-700 focus-visible:outline focus-visible:outline-2 focus-visible:outline-pink-600"
        >
          <ArrowLeft className="h-4 w-4" aria-hidden="true" />
          Back to home
        </Link>
        <Link
          to="/#contact"
          className="inline-flex min-h-11 items-center gap-2 rounded-full border border-pink-200 bg-white px-3 text-sm font-semibold text-pink-700 transition-colors hover:border-pink-300 hover:bg-pink-100 focus-visible:outline focus-visible:outline-2 focus-visible:outline-pink-600"
        >
          <CircleHelp className="h-4 w-4" aria-hidden="true" />
          Get help
        </Link>
      </nav>

      <div className="flex flex-1 items-center justify-center px-4 pb-8 pt-4 sm:pb-14">
        {children}
      </div>
    </main>
  );
}
