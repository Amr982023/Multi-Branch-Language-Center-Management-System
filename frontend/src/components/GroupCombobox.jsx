import { useEffect, useMemo, useRef, useState } from "react";
import { ChevronDown, Search, X } from "lucide-react";

// ── Group combobox ────────────────────────────────────────────────────────────
// Lifted out of Payments.jsx so the record-payment form and the create-session
// form share one picker: search box, clear, name plus language/level/strategy.
//
// showDateFilters adds a year and a month select above the search box. Both
// default to "All" and narrow the list by the group's creation date
// (GroupResponse.CreatedAt, which groupsApi.getByBranch already returns). The
// toolbar filter on the Payments page does not pass it, so its picker is exactly
// what it was before.

const MONTHS = [
  "Jan",
  "Feb",
  "Mar",
  "Apr",
  "May",
  "Jun",
  "Jul",
  "Aug",
  "Sep",
  "Oct",
  "Nov",
  "Dec",
];

function createdDate(group) {
  if (!group?.createdAt) return null;
  const d = new Date(group.createdAt);
  return Number.isNaN(d.getTime()) ? null : d;
}

export default function GroupCombobox({
  groups = [],
  value,
  onChange,
  disabled,
  placeholder,
  showDateFilters = false,
  label,
  error,
  className = "",
}) {
  const [open, setOpen] = useState(false);
  const [search, setSearch] = useState("");
  const [year, setYear] = useState("");
  const [month, setMonth] = useState("");
  const containerRef = useRef(null);
  const inputRef = useRef(null);

  const selected = groups.find((g) => String(g.id) === String(value)) || null;

  useEffect(() => {
    const handler = (e) => {
      if (containerRef.current && !containerRef.current.contains(e.target)) {
        setOpen(false);
        setSearch("");
      }
    };
    document.addEventListener("mousedown", handler);
    return () => document.removeEventListener("mousedown", handler);
  }, [value]);

  // Years that actually contain groups, newest first.
  const years = useMemo(() => {
    const set = new Set();
    groups.forEach((g) => {
      const d = createdDate(g);
      if (d) set.add(d.getFullYear());
    });
    return [...set].sort((a, b) => b - a);
  }, [groups]);

  const dateFiltered = useMemo(() => {
    if (!showDateFilters || (!year && !month)) return groups;
    return groups.filter((g) => {
      const d = createdDate(g);
      if (!d) return false;
      if (year && String(d.getFullYear()) !== year) return false;
      if (month && String(d.getMonth() + 1) !== month) return false;
      return true;
    });
  }, [groups, year, month, showDateFilters]);

  const filtered = useMemo(() => {
    if (!search.trim()) return dateFiltered;
    const q = search.toLowerCase();
    return dateFiltered.filter(
      (g) =>
        g.name?.toLowerCase().includes(q) ||
        g.languageName?.toLowerCase().includes(q) ||
        g.levelCode?.toLowerCase().includes(q) ||
        g.language?.toLowerCase().includes(q) ||
        g.level?.toLowerCase().includes(q) ||
        g.code?.toLowerCase().includes(q),
    );
  }, [dateFiltered, search]);

  const handleOpen = () => {
    if (disabled) return;
    setSearch("");
    setYear("");
    setMonth("");
    setOpen(true);
    setTimeout(() => inputRef.current?.focus(), 0);
  };

  const handleSelect = (group) => {
    onChange(group.id);
    setSearch("");
    setOpen(false);
  };

  const handleClear = (e) => {
    e.stopPropagation();
    onChange("");
    setSearch("");
    setOpen(false);
  };

  const isDateNarrowed = showDateFilters && (year !== "" || month !== "");

  return (
    <div className={className}>
      {label && <label className="label">{label}</label>}

      <div ref={containerRef} className="relative">
        <button
          type="button"
          onClick={handleOpen}
          disabled={disabled}
          className={`input w-full text-sm text-left flex items-center gap-2 pr-8 ${
            disabled ? "opacity-60 cursor-not-allowed" : "cursor-pointer"
          } ${error ? "border-red-400" : ""}`}
        >
          {selected ? (
            <span className="flex-1 truncate text-gray-800 dark:text-gray-100">
              {selected.name}{" "}
              <span className="text-gray-400 text-xs">
                ({selected.languageName ?? selected.language ?? ""}{" "}
                {selected.levelCode ?? selected.level ?? ""}) ·{" "}
                {selected.paymentStrategy || "MONTHLY"}
              </span>
            </span>
          ) : (
            <span className="flex-1 text-gray-400">
              {placeholder ?? `— Select Group (${groups.length} available) —`}
            </span>
          )}
          <span className="absolute right-2 top-1/2 -translate-y-1/2 flex items-center gap-1">
            {selected && (
              <span
                onClick={handleClear}
                className="text-gray-400 hover:text-gray-600 dark:hover:text-gray-200 cursor-pointer p-0.5"
              >
                <X size={12} />
              </span>
            )}
            <ChevronDown
              size={13}
              className={`text-gray-400 transition-transform duration-150 ${open ? "rotate-180" : ""}`}
            />
          </span>
        </button>

        {open && (
          <div className="absolute z-50 mt-1 w-full bg-white dark:bg-gray-800 border border-gray-200 dark:border-gray-600 rounded-xl shadow-xl overflow-hidden">
            <div className="p-2 border-b border-gray-100 dark:border-gray-700 space-y-2">
              {showDateFilters && (
                <div className="flex items-center gap-2">
                  <select
                    className="input text-sm py-1.5"
                    value={year}
                    onChange={(e) => setYear(e.target.value)}
                    aria-label="Filter groups by year"
                  >
                    <option value="">All years</option>
                    {years.map((y) => (
                      <option key={y} value={String(y)}>
                        {y}
                      </option>
                    ))}
                  </select>
                  <select
                    className="input text-sm py-1.5"
                    value={month}
                    onChange={(e) => setMonth(e.target.value)}
                    aria-label="Filter groups by month"
                  >
                    <option value="">All months</option>
                    {MONTHS.map((m, i) => (
                      <option key={m} value={String(i + 1)}>
                        {m}
                      </option>
                    ))}
                  </select>
                </div>
              )}

              <div className="relative">
                <Search
                  size={13}
                  className="absolute left-2.5 top-1/2 -translate-y-1/2 text-gray-400 pointer-events-none"
                />
                <input
                  ref={inputRef}
                  type="text"
                  placeholder={`Search ${dateFiltered.length} groups…`}
                  value={search}
                  onChange={(e) => setSearch(e.target.value)}
                  className="input w-full pl-8 text-sm"
                  onKeyDown={(e) => {
                    if (e.key === "Escape") {
                      setOpen(false);
                      setSearch("");
                    }
                    if (e.key === "Enter" && filtered.length === 1)
                      handleSelect(filtered[0]);
                  }}
                />
              </div>
            </div>
            <ul className="max-h-52 overflow-y-auto py-1">
              {groups.length === 0 ? (
                <li className="px-3 py-2 text-sm text-gray-400 text-center">
                  No groups loaded yet
                </li>
              ) : filtered.length === 0 ? (
                <li className="px-3 py-2 text-sm text-gray-400 text-center">
                  {search.trim()
                    ? `No groups match "${search}"`
                    : isDateNarrowed
                      ? "No groups were created in this period."
                      : "No groups match these filters."}
                </li>
              ) : (
                filtered.map((g) => (
                  <li
                    key={g.id}
                    onClick={() => handleSelect(g)}
                    className={`px-3 py-2 text-sm cursor-pointer flex items-center gap-2 hover:bg-gray-100 dark:hover:bg-gray-700 transition-colors ${
                      String(g.id) === String(value)
                        ? "bg-blue-50 dark:bg-blue-900/30 text-blue-700 dark:text-blue-300"
                        : "text-gray-800 dark:text-gray-200"
                    }`}
                  >
                    <span className="flex-1 min-w-0">
                      <span className="font-medium">{g.name}</span>
                      <span className="text-xs text-gray-400 ml-1.5">
                        {g.languageName ?? g.language ?? ""}{" "}
                        {g.levelCode ?? g.level ?? ""}
                      </span>
                    </span>
                    <span className="text-xs text-gray-400 flex-shrink-0">
                      {g.paymentStrategy || "MONTHLY"}
                    </span>
                  </li>
                ))
              )}
            </ul>
          </div>
        )}
      </div>

      {error && <p className="text-red-500 text-xs mt-1">{error}</p>}
    </div>
  );
}
