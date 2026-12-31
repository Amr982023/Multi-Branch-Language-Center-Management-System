import { useParams, useSearchParams, useNavigate } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { ArrowLeft, Printer, IdCard } from "lucide-react";
import { groupsApi } from "../services/endpoints";
import QrCardSheet from "../components/QrCardSheet";

const NO_AUTO_REFETCH = {
  staleTime: Infinity,
  refetchOnWindowFocus: false,
  refetchOnMount: false,
  refetchOnReconnect: false,
};

/**
 * Printable student cards for one group: all students, or one student when the
 * route carries ?student=<id>. Printing is the browser's own print dialog - choose
 * "Save as PDF" there for the file the print shop needs.
 */
export default function QrCards() {
  const { id: groupId } = useParams();
  const [params] = useSearchParams();
  const studentId = params.get("student") || undefined;
  const navigate = useNavigate();

  const { data: group } = useQuery({
    queryKey: ["group", groupId],
    queryFn: () => groupsApi.getById(groupId),
    select: (r) => r.data?.data,
    enabled: !!groupId,
    ...NO_AUTO_REFETCH,
  });

  const { data: cards = [], isLoading } = useQuery({
    queryKey: ["groupCards", groupId, studentId || "all"],
    queryFn: () => groupsApi.getCards(groupId, studentId),
    select: (r) => r.data?.data || [],
    enabled: !!groupId,
    ...NO_AUTO_REFETCH,
  });

  return (
    <div className="min-h-screen bg-gray-100 dark:bg-gray-950">
      <div className="qr-no-print sticky top-0 z-10 bg-white dark:bg-gray-900 border-b border-gray-200 dark:border-gray-800">
        <div className="max-w-6xl mx-auto px-4 py-3 flex items-center gap-3 flex-wrap">
          <button
            onClick={() => navigate(-1)}
            className="flex items-center gap-2 text-sm text-gray-500 hover:text-gray-800 dark:hover:text-gray-200 transition-colors"
          >
            <ArrowLeft size={16} />
            Back
          </button>
          <div className="h-5 w-px bg-gray-200 dark:bg-gray-700" />
          <div className="flex items-center gap-2">
            <IdCard size={16} className="text-[#1A3C6E] dark:text-blue-400" />
            <div>
              <p className="text-sm font-semibold text-gray-800 dark:text-gray-100">
                Student cards{group?.name ? ` — ${group.name}` : ""}
              </p>
              <p className="text-xs text-gray-500">
                {cards.length} card{cards.length === 1 ? "" : "s"} · A4 · 8 per page ·
                85.6 × 54 mm
              </p>
            </div>
          </div>
          <button
            onClick={() => window.print()}
            disabled={!cards.length}
            className="ml-auto flex items-center gap-2 px-4 py-2 text-sm rounded-lg bg-[#1A3C6E] text-white hover:bg-[#15315a] disabled:opacity-50 transition-colors"
          >
            <Printer size={14} />
            Print / Save as PDF
          </button>
        </div>
      </div>

      <div className="pt-6 overflow-x-auto">
        {isLoading ? (
          <div className="flex items-center justify-center py-20">
            <div className="w-10 h-10 border-4 border-[#1A3C6E] border-t-transparent rounded-full animate-spin" />
          </div>
        ) : cards.length === 0 ? (
          <div className="text-center py-20 text-gray-400">
            <IdCard size={32} className="mx-auto mb-2 opacity-30" />
            <p className="text-sm">No students to print in this group.</p>
          </div>
        ) : (
          <QrCardSheet cards={cards} />
        )}
      </div>
    </div>
  );
}
